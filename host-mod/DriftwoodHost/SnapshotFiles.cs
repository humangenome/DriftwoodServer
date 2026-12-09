using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;

namespace DriftwoodHost
{
	// The file half of world snapshots: unpacking an archive into the staged-restore folder and the
	// link checks around it. No Unity or BepInEx dependency, so the test
	// project links it. SnapshotStore keeps the game half (saving the world first, the world
	// name, ending the process).
	internal static class SnapshotFiles
	{
		// UNPACKED SIZE, COUNTED AS THE BYTES REALLY COME OUT. The upload cap
		// (SnapshotStore.MaxImportBytes, also 64 MB) limits the zip, not what is inside it: a
		// zip of zeros a few hundred KB long can unpack to many GB and fill the drive. The sizes
		// a zip states are only what it claims, so every byte written is counted and the restore
		// stops at this line. A How to Fish world is a small text file (real backups of whole
		// save folders are tens of KB compressed), so the same 64 MB as the upload cap is far
		// above any real world and keeps one number for both ends.
		internal const long MaxUnpackedBytes = 64L * 1024L * 1024L;

		// FILES IN ONE ARCHIVE. A save folder holds a handful of files: each world's .txt, the
		// game's local.txt and this mod's leaderboard per world. A thousand is far above that and
		// still stops an archive of a million empty entries from making a million files.
		internal const int MaxEntries = 1000;

		// WHAT THE OWNER IS TOLD, word for word as approved on 2026-11-18. The first two name the
		// caps above (64 MB, 1,000 files); a test holds them together. Which folder was a link
		// goes to the host log only (LastLinkProblem), never to the owner.
		internal const string TooBigWords = "Your world is safe. That zip holds more than 64 MB, far more than a How to Fish world. Zip only the Saves folder and try again.";
		internal const string DamagedWords = "Your world is safe. That zip is damaged. Make the zip again and upload it.";
		internal const string TooManyFilesWords = "Your world is safe. That zip has more than 1,000 files. Zip only the Saves folder and try again.";
		internal const string LinkWords = "Nothing was changed. A folder on this server points somewhere else, so the restore stopped. Contact your host.";
		// A backup or an upload refused because the snapshot store is a link (approved 2026-11-18).
		internal const string BackupLinkWords = "Nothing was changed. A folder on this server points somewhere else, so the backup stopped. Contact your host.";

		// The folder behind the last LinkWords or BackupLinkWords refusal, for the host log. Callers
		// hold the snapshot store's lock.
		internal static string LastLinkProblem;

		// Anything unexpected during a restore, upload or backup. The owner gets this fixed sentence;
		// the exception's own text goes to the host log only (LastFailureDetail), because it can carry
		// the server's paths (Security, 2026-11-19).
		internal const string UnexpectedWords = "Your world was not changed. The server could not finish this. Try again, and contact your host if it happens again.";

		// Refused for room, word for word: a backup, then a restore, upload or world copy (approved 2026-11-22).
		internal const string BackupNoRoomWords = "Your other backups are safe. This one wasn't saved because the server's drive is almost full. Free up space, or ask your host.";
		internal const string RestoreNoRoomWords = "Your world is safe. It wasn't replaced because the server's drive is too full to back it up first. Free up space, or ask your host.";

		// The exception behind the last UnexpectedWords from Stage, for the host log.
		internal static string LastFailureDetail;

		// Why Stage last refused a zip, for the host log: which entry, by its place in the zip, and what was
		// wrong with it. Never the entry's name or a path. The owner gets one of the fixed sentences above.
		internal static string LastRefusalDetail;

		// Null when a backup or an upload may write into the snapshot store, else the owner's words
		// (BackupLinkWords); which folder it was is in LastLinkProblem.
		internal static string StoreLinkProblem(string instanceRoot, string snapshotDirectory)
		{
			string problem = FolderLinks.Problem(instanceRoot, snapshotDirectory);
			if (problem == null) return null;
			LastLinkProblem = problem;
			return BackupLinkWords;
		}

		// THE FLOOR. No backup, upload or restore unpack is written that would leave the drive with less
		// free space than this. It is refused, and nothing stored is removed to make room. The folder itself
		// is asked, so a folder kept on another drive answers for that drive. A drive that can't be read
		// refuses nothing.
		internal const long FreeSpaceFloorBytes = 2L * 1024L * 1024L * 1024L;

		internal static Func<string, long?> FreeBytes = FreeBytesOf;

		internal static bool HasRoom(string folder, long bytes)
		{
			long? free = FreeBytes(folder);
			return !free.HasValue || free.Value - bytes >= FreeSpaceFloorBytes;
		}

		private static long? FreeBytesOf(string folder)
		{
			try
			{
				if (Path.DirectorySeparatorChar != '\\') return new DriveInfo(folder).AvailableFreeSpace;
				ulong available, total, free;
				if (!GetDiskFreeSpaceExW(folder, out available, out total, out free)) return null;
				return (long)Math.Min(available, (ulong)long.MaxValue);
			}
			catch { return null; }
		}

		[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool GetDiskFreeSpaceExW(string directory, out ulong available, out ulong total, out ulong free);

		// The staged-restore folder inside the snapshot store. The leading dot keeps it out of the
		// *.zip listing.
		internal const string PendingName = ".pending-restore";

		internal static string PendingDirectory(string snapshotDirectory)
		{
			return Path.Combine(snapshotDirectory, PendingName);
		}

		// Null when every folder a restore writes into, moves files through or deletes is a real
		// folder: the snapshot store, the staged-restore folder in it, the save folder, and the
		// save folder's two side folders the swap uses. Checked before a restore is staged, and
		// again at the next start before the staged world is swapped in.
		internal static string RestoreLinkProblem(string instanceRoot, string snapshotDirectory, string saveDirectory)
		{
			return FolderLinks.FirstProblem(instanceRoot,
				snapshotDirectory,
				PendingDirectory(snapshotDirectory),
				saveDirectory,
				WorldSwap.IncomingFolder(saveDirectory),
				WorldSwap.ReplacedFolder(saveDirectory));
		}

		// Unpacks the archive into a fresh staged-restore folder. On any failure the staged
		// folder is thrown away and nothing else has changed.
		internal static bool Stage(string archivePath, string instanceRoot, string snapshotDirectory, string saveDirectory, out string failure)
		{
			return Stage(archivePath, instanceRoot, snapshotDirectory, saveDirectory, MaxUnpackedBytes, MaxEntries, out failure);
		}

		internal static bool Stage(string archivePath, string instanceRoot, string snapshotDirectory, string saveDirectory,
			long maxBytes, int maxEntries, out string failure)
		{
			string pending = PendingDirectory(snapshotDirectory);
			LastRefusalDetail = null;
			// Before anything is deleted: a previous staged restore is removed below, and removing
			// it through a link would remove whatever the link points at.
			string link = RestoreLinkProblem(instanceRoot, snapshotDirectory, saveDirectory);
			if (link != null)
			{
				LastLinkProblem = link;
				failure = LinkWords;
				return false;
			}
			try
			{
				// A previous staged restore that never got applied is superseded by this one, not
				// merged with it.
				FolderLinks.DeleteIfReal(pending);
				Directory.CreateDirectory(pending);
				// Again, right before the unpack writes anything.
				link = RestoreLinkProblem(instanceRoot, snapshotDirectory, saveDirectory);
				if (link != null)
				{
					LastLinkProblem = link;
					failure = LinkWords;
					Discard(pending);
					return false;
				}
				if (!Extract(archivePath, pending, maxBytes, maxEntries, out failure))
				{
					Discard(pending);
					return false;
				}
			}
			catch (Exception exception)
			{
				LastFailureDetail = exception.GetType().Name + ": " + exception.Message;
				failure = UnexpectedWords;
				Discard(pending);
				return false;
			}
			return true;
		}

		// Never through a link.
		internal static void Discard(string directory)
		{
			try { FolderLinks.DeleteIfReal(directory); } catch { }
		}

		// ZIP SLIP. An archive entry name is attacker-controlled - the launcher lets a player
		// upload any zip they like - and "..\..\How to Fish\BepInEx\plugins\evil.dll" is a
		// perfectly legal entry name. Every entry is cut to its bare file name, resolved against
		// the destination and refused if it lands outside it.
		//
		// A single common leading directory is stripped, because a customer zipping their own
		// Saves folder produces "Saves/world.txt" and refusing that would be pedantry.
		//
		// The size checks count what really comes out: an entry that holds more than it states is
		// refused, and so is an archive whose files together pass maxBytes. The copy stops before
		// the chunk that would cross either line, so no more than maxBytes is ever written.
		//
		// SECURITY'S RESTORE SET (2026-11-17). Before anything is written, CheckBeforeUnpack reads the
		// zip's directory and refuses an entry whose path leaves the folder (".." above the top, rooted,
		// UNC or drive-relative, with '/' and '\' both read as separators), a name Windows does not
		// store as the plain file it spells (a device name such as CON, NUL, COM1 or LPT1, with or
		// without an extension, or a name ending in a dot or a space) or cannot store at all (':' and
		// the like), sizes that state more than maxBytes, and sizes that would leave the drive under the
		// 2 GiB floor. Then, as each entry is unpacked, its data must be exactly the size it states and
		// match its CRC-32: the zip reader stops a compressed entry at its stated size on some runtimes,
		// so an entry that states less than it holds would otherwise unpack cut short, and only its
		// checksum shows that. All of it happens inside the staged-restore folder, before the restore
		// ends the game, and any refusal throws the staged folder away (Stage).
		internal static bool Extract(string archivePath, string destination, long maxBytes, int maxEntries, out string failure)
		{
			failure = null;
			string destinationFull = Path.GetFullPath(destination).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
			using (ZipArchive archive = ZipFile.OpenRead(archivePath))
			{
				if (archive.Entries.Count > maxEntries)
				{
					failure = TooManyFilesWords;
					return false;
				}
				if (!CheckBeforeUnpack(archive, destination, maxBytes, out failure)) return false;
				long left = maxBytes;
				string prefix = CommonPrefix(archive);
				int place = 0;
				foreach (ZipArchiveEntry entry in archive.Entries)
				{
					place++;
					if (string.IsNullOrEmpty(entry.Name)) continue; // a directory entry
					string relative = Separators(entry.FullName);
					if (prefix.Length > 0 && relative.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
					{
						relative = relative.Substring(prefix.Length);
					}
					// Flatten. This game keeps every save file directly in Saves\, so a nested
					// path in an archive is either noise or an attempt at something.
					relative = Path.GetFileName(relative);
					if (relative.Length == 0) continue;

					string target = Path.GetFullPath(Path.Combine(destination, relative));
					if (!target.StartsWith(destinationFull, StringComparison.OrdinalIgnoreCase))
					{
						failure = "that archive tries to write outside this server's save directory";
						return false;
					}
					long written;
					uint crc;
					try
					{
						using (Stream source = entry.Open())
						using (FileStream output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None))
						{
							if (!CopyCapped(source, output, entry.Length, ref left, maxBytes, out failure, out written, out crc))
							{
								Refused(place, failure == TooBigWords ? "the zip unpacks to more than " + maxBytes + " bytes in all" : "it holds more than the " + entry.Length + " bytes it states");
								return false;
							}
						}
					}
					catch (InvalidDataException exception)
					{
						// The data itself can't be read: a broken deflate stream, or a runtime that checks the
						// checksum itself.
						Refused(place, "its data can't be read (" + exception.GetType().Name + ")");
						failure = DamagedWords;
						return false;
					}
					if (written != entry.Length)
					{
						Refused(place, "it holds " + written + " bytes but states " + entry.Length);
						failure = DamagedWords;
						return false;
					}
					if (crc != entry.Crc32)
					{
						Refused(place, "its data does not match its CRC-32");
						failure = DamagedWords;
						return false;
					}
					// What ExtractToFile did: the file keeps the time the archive gives it.
					try { File.SetLastWriteTime(target, entry.LastWriteTime.DateTime); } catch { }
				}
			}
			return true;
		}

		// Reads only the zip's directory, writes nothing. False with the owner's words when an entry's
		// path or name is refused (DamagedWords: a zip of a real Saves folder never has one), when the
		// sizes the zip states pass maxBytes (TooBigWords), or when unpacking what it states would leave
		// the drive under the floor (RestoreNoRoomWords, approved for a restore refused for room).
		internal static bool CheckBeforeUnpack(ZipArchive archive, string destination, long maxBytes, out string failure)
		{
			failure = null;
			long stated = 0;
			int place = 0;
			foreach (ZipArchiveEntry entry in archive.Entries)
			{
				place++;
				string problem = EntryNameProblem(entry.FullName);
				if (problem != null)
				{
					Refused(place, problem);
					failure = DamagedWords;
					return false;
				}
				if (entry.Length < 0)
				{
					Refused(place, "it states a negative size");
					failure = DamagedWords;
					return false;
				}
				stated += entry.Length;
				if (stated > maxBytes)
				{
					Refused(place, "the zip states more than " + maxBytes + " bytes in all");
					failure = TooBigWords;
					return false;
				}
			}
			if (!HasRoom(destination, stated))
			{
				Refused(0, "unpacking " + stated + " bytes would leave the drive under " + FreeSpaceFloorBytes + " bytes free");
				failure = RestoreNoRoomWords;
				return false;
			}
			return true;
		}

		private static void Refused(int place, string why)
		{
			LastRefusalDetail = place > 0 ? "zip entry " + place + ": " + why : why;
		}

		// '/' and '\' are both separators in a zip, whatever system the server runs on.
		private static string Separators(string fullName)
		{
			return fullName.Replace('\\', '/').Replace('/', Path.DirectorySeparatorChar);
		}

		// Null when the entry's path may be unpacked, else why not (for the host log). The path is read
		// with '/' and '\' both as separators, and every part of it is checked, not only the file name.
		internal static string EntryNameProblem(string fullName)
		{
			if (fullName == null) return "it has no name";
			foreach (char c in fullName)
			{
				// ':' also covers a drive-relative path ("C:x") and an alternate data stream.
				if (c < 32 || c == ':' || c == '*' || c == '?' || c == '"' || c == '<' || c == '>' || c == '|')
					return "its name has a character Windows can't store in a file name";
			}
			string path = fullName.Replace('\\', '/');
			if (path.StartsWith("/", StringComparison.Ordinal))
				return "its path starts at the top of a drive or a network share";
			int depth = 0;
			foreach (string part in path.Split('/'))
			{
				if (part.Length == 0 || part == ".") continue;
				if (part == "..")
				{
					if (--depth < 0) return "its path leaves the folder it unpacks into";
					continue;
				}
				depth++;
				char last = part[part.Length - 1];
				if (last == '.' || last == ' ') return "a part of its name ends in a dot or a space";
				int dot = part.IndexOf('.');
				string stem = (dot < 0 ? part : part.Substring(0, dot)).TrimEnd(' ');
				if (DeviceNames.Contains(stem)) return "a part of its name is a Windows device name";
			}
			return null;
		}

		// Names that open a device on Windows instead of a file, with or without an extension: CON, PRN,
		// AUX, NUL, CONIN$, CONOUT$, COM0-9 and LPT0-9, and COM and LPT with a superscript 1, 2 or 3.
		private static readonly HashSet<string> DeviceNames = BuildDeviceNames();

		private static HashSet<string> BuildDeviceNames()
		{
			var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$" };
			for (int i = 0; i <= 9; i++) { names.Add("COM" + i); names.Add("LPT" + i); }
			foreach (string superscript in new[] { "¹", "²", "³" })
			{
				names.Add("COM" + superscript);
				names.Add("LPT" + superscript);
			}
			return names;
		}

		// Copies one entry, counting the bytes as they really come out. False, before the chunk
		// that crosses the line is written, when the entry holds more than it states or the
		// archive passes its cap. Some runtimes stop a compressed entry at its stated size and
		// some do not, and a stored entry is read for as long as its data runs, so this does not
		// rely on either.
		internal static bool CopyCapped(Stream source, Stream destination, long statedLength, ref long left, long maxBytes, out string failure)
		{
			return CopyCapped(source, destination, statedLength, ref left, maxBytes, out failure, out _, out _);
		}

		// The same, also giving the bytes really written and their CRC-32 (as zip computes it).
		internal static bool CopyCapped(Stream source, Stream destination, long statedLength, ref long left, long maxBytes,
			out string failure, out long written, out uint crc32)
		{
			failure = null;
			written = 0;
			uint crc = 0xFFFFFFFFu;
			crc32 = 0;
			byte[] buffer = new byte[81920];
			int read;
			while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
			{
				if (written + read > statedLength)
				{
					failure = DamagedWords;
					return false;
				}
				if (read > left)
				{
					failure = TooBigWords;
					return false;
				}
				destination.Write(buffer, 0, read);
				for (int i = 0; i < read; i++) crc = Crc32Table[(crc ^ buffer[i]) & 0xFF] ^ (crc >> 8);
				written += read;
				left -= read;
			}
			crc32 = crc ^ 0xFFFFFFFFu;
			return true;
		}

		// CRC-32 as zip uses it (IEEE 802.3, reflected, polynomial 0xEDB88320).
		private static readonly uint[] Crc32Table = BuildCrc32Table();

		private static uint[] BuildCrc32Table()
		{
			uint[] table = new uint[256];
			for (uint i = 0; i < 256; i++)
			{
				uint c = i;
				for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
				table[i] = c;
			}
			return table;
		}

		private static string CommonPrefix(ZipArchive archive)
		{
			string prefix = null;
			foreach (ZipArchiveEntry entry in archive.Entries)
			{
				if (string.IsNullOrEmpty(entry.Name)) continue;
				string full = Separators(entry.FullName);
				int slash = full.IndexOf(Path.DirectorySeparatorChar);
				if (slash <= 0) return string.Empty; // something sits at the root: no common prefix
				string head = full.Substring(0, slash + 1);
				if (prefix == null) prefix = head;
				else if (!string.Equals(prefix, head, StringComparison.OrdinalIgnoreCase)) return string.Empty;
			}
			return prefix ?? string.Empty;
		}
	}
}
