using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace DriftwoodHost
{
	// World snapshots: the launcher's "World backups" dialog.
	//
	// WHY IT LIVES IN THE MOD AND NOT IN A SUPERVISOR. Every sibling puts snapshots in its
	// .NET supervisor. Driftwood's supervisor question is OPEN (review item S1: the .NET
	// DriftwoodServer is unshipped, production is an inline PowerShell loop that cannot serve
	// HTTP), so building on it would make this feature's existence depend on a decision
	// nobody has taken. The host mod is the one component that is definitely on the fleet -
	// the firewall rule itself is derived from whether DriftwoodHost.dll is installed - so
	// the API lives here and the S1 decision cannot invalidate it.
	//
	// THE ONE THING IT DOES DEPEND ON: restoring a world requires the process to end and be
	// brought back. Both candidate supervisors relaunch a host that exits - that is what a
	// supervisor is - so the dependency is on the property, not on which one wins.
	internal static class SnapshotStore
	{
		// A How to Fish world is a text file, so this bound is enormous relative to a real
		// save. It is here to stop an upload from filling a customer's drive, not to be a
		// realistic size. It limits the zip; SnapshotFiles.MaxUnpackedBytes limits what comes
		// out of it.
		internal const long MaxImportBytes = 64L * 1024L * 1024L;

		// A stored backup is never removed by this store: not for its age, not for how many there
		// are. It may be the only copy of that world, and a removal has no undo.

		private static string _saveDirectory = string.Empty;
		private static string _snapshotDirectory = string.Empty;
		// The server's own folder. Links are checked from here down, never above it.
		private static string _instanceRoot = string.Empty;
		private static string _worldName = string.Empty;
		private static readonly object Sync = new object();
		// The staged-restore directory's marker (the directory is SnapshotFiles.PendingName). The
		// marker is written LAST so a half-extracted stage is never mistaken for a complete one.
		private const string MarkerName = "restore.id";
		private static string _pendingId = string.Empty;

		// path -> (size, mtime ticks, sha256). Hashing a small text zip is cheap, but the
		// launcher lists snapshots on every dialog open and every refresh, and rehashing the
		// whole store each time is work nobody asked for.
		private static readonly Dictionary<string, string[]> HashCache = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);

		internal sealed class Summary
		{
			internal string Id = string.Empty;
			internal long TakenUnix;
			internal long SizeBytes;
			internal string Sha256 = string.Empty;
		}

		internal static bool Ready => _saveDirectory.Length > 0 && _snapshotDirectory.Length > 0;

		internal static string Directory_ => _snapshotDirectory;

		internal static void Initialise(string saveDirectory, string instanceRoot, string worldName)
		{
			_saveDirectory = (saveDirectory ?? string.Empty).Replace('/', Path.DirectorySeparatorChar).TrimEnd(Path.DirectorySeparatorChar);
			_worldName = (worldName ?? string.Empty).Trim();
			string root = (instanceRoot ?? string.Empty).Trim();
			if (root.Length == 0 || _saveDirectory.Length == 0)
			{
				// Not fatal, and not silent. Without a resolved pair the snapshot routes answer
				// "not available on this server" instead of pretending to work.
				Plugin.Log?.LogWarning("World snapshots are unavailable: the save directory or the instance root could not be resolved.");
				_snapshotDirectory = string.Empty;
				return;
			}
			_instanceRoot = root;
			_snapshotDirectory = Path.Combine(root, "Snapshots");
			try { System.IO.Directory.CreateDirectory(_snapshotDirectory); }
			catch (Exception exception)
			{
				Plugin.Log?.LogWarning("World snapshots are unavailable: " + _snapshotDirectory + " could not be created (" + exception.Message + ").");
				_snapshotDirectory = string.Empty;
			}
		}

		// ------------------------------------------------------------------
		// Listing
		// ------------------------------------------------------------------
		internal static List<Summary> List()
		{
			List<Summary> list = new List<Summary>();
			if (!Ready) return list;
			string[] files;
			try { files = System.IO.Directory.GetFiles(_snapshotDirectory, "*.zip"); }
			catch { return list; }

			foreach (string file in files)
			{
				try
				{
					FileInfo info = new FileInfo(file);
					list.Add(new Summary
					{
						Id = Path.GetFileNameWithoutExtension(file),
						TakenUnix = ToUnix(info.LastWriteTimeUtc),
						SizeBytes = info.Length,
						Sha256 = CachedHash(info)
					});
				}
				catch { }
			}
			list.Sort((a, b) => b.TakenUnix.CompareTo(a.TakenUnix));
			return list;
		}

		// ------------------------------------------------------------------
		// Creating
		// ------------------------------------------------------------------
		// FLUSH FIRST, ALWAYS. A snapshot taken before the world is flushed captures the file
		// the flush was about to replace - a valid-looking archive of stale data, which is the
		// worst possible failure for a backup because it only shows up when it is restored.
		internal static bool Create(string reason, out string id, out string failure)
		{
			id = string.Empty;
			failure = null;
			if (!Ready)
			{
				failure = "this server has no snapshot storage configured";
				return false;
			}

			string saveFailure;
			Exception saveError = null;
			bool flushed = false;
			bool ran = MainThread.Run(() =>
			{
				// An exception stays here: its text can carry the server's paths, so it goes to the host
				// log and the owner gets the fixed sentence (Security, 2026-11-19).
				try { flushed = WorldLifecycle.FlushForSnapshot(); }
				catch (Exception exception) { saveError = exception; }
			}, 15000, out saveFailure);
			if (saveError != null)
			{
				failure = Unexpected("World backup save", saveError);
				return false;
			}
			if (!ran || !flushed)
			{
				// Refuse rather than snapshot anyway. An unflushed snapshot is the stale-archive
				// trap above, and a customer who is told "could not save" will retry; one handed
				// a silently stale backup will not.
				failure = "the world could not be saved before the snapshot (" + (ran ? "the game refused the request" : saveFailure) + ")";
				return false;
			}

			lock (Sync)
			{
				failure = StoreLinkProblem();
				if (failure != null) return false;
				string candidate = NewId(reason);
				string path = Path.Combine(_snapshotDirectory, candidate + ".zip");
				// Written under a name the backup list never reads (it lists *.zip only), then renamed: a
				// backup that fails part way never shows up as a backup, so the owner's "nothing was
				// changed" holds (Security, 2026-11-19).
				string partial = Path.Combine(_snapshotDirectory, candidate + ".partial");
				try
				{
					if (!System.IO.Directory.Exists(_saveDirectory))
					{
						failure = "this server's save directory does not exist yet";
						return false;
					}
					long bytes = 0;
					foreach (string file in System.IO.Directory.GetFiles(_saveDirectory)) bytes += new FileInfo(file).Length;
					if (!SnapshotFiles.HasRoom(_snapshotDirectory, bytes))
					{
						failure = SnapshotFiles.BackupNoRoomWords;
						Plugin.Log?.LogWarning(failure);
						return false;
					}
					if (File.Exists(partial)) File.Delete(partial);
					ZipDirectory(_saveDirectory, partial);
					File.Move(partial, path);
					id = candidate;
				}
				catch (Exception exception)
				{
					try { if (File.Exists(partial)) File.Delete(partial); } catch { }
					failure = Unexpected("World backup", exception);
					return false;
				}
			}
			Plugin.Log?.LogInfo("World snapshot " + id + " taken (" + reason + ").");
			return true;
		}

		// ------------------------------------------------------------------
		// Resolving an id from a URL. Path traversal lives here or nowhere.
		// ------------------------------------------------------------------
		internal static string ResolvePath(string id)
		{
			if (!Ready || string.IsNullOrEmpty(id)) return null;
			foreach (char c in id)
			{
				bool allowed = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') ||
					(c >= '0' && c <= '9') || c == '-' || c == '_' || c == '.';
				if (!allowed) return null;
			}
			// ".." is composed entirely of allowed characters, so the character filter above is
			// not on its own enough. Both checks, deliberately.
			if (id.IndexOf("..", StringComparison.Ordinal) >= 0) return null;
			string path = Path.Combine(_snapshotDirectory, id + ".zip");
			string full = Path.GetFullPath(path);
			if (!full.StartsWith(Path.GetFullPath(_snapshotDirectory) + Path.DirectorySeparatorChar.ToString(), StringComparison.OrdinalIgnoreCase)) return null;
			return File.Exists(full) ? full : null;
		}

		internal static string HashOf(string path)
		{
			try { return CachedHash(new FileInfo(path)); }
			catch { return string.Empty; }
		}

		// ------------------------------------------------------------------
		// Importing an uploaded zip
		// ------------------------------------------------------------------
		// The uploaded file has already been written to a temp path by the HTTP layer (which
		// streams it and never buffers a body in memory). This validates it, files it in the
		// store as a real snapshot, and hands back its id.
		internal static bool Adopt(string temporaryZipPath, out string id, out string failure)
		{
			id = string.Empty;
			failure = null;
			if (!Ready)
			{
				failure = "this server has no snapshot storage configured";
				return false;
			}
			try
			{
				using (ZipArchive archive = ZipFile.OpenRead(temporaryZipPath))
				{
					if (archive.Entries.Count == 0)
					{
						failure = "that file is empty";
						return false;
					}
				}
			}
			catch (Exception)
			{
				failure = "that file is not a readable zip archive";
				return false;
			}

			lock (Sync)
			{
				failure = StoreLinkProblem();
				if (failure != null) return false;
				string candidate = NewId("imported");
				string path = Path.Combine(_snapshotDirectory, candidate + ".zip");
				// The same: copied under a name the list never reads, then renamed.
				string partial = Path.Combine(_snapshotDirectory, candidate + ".partial");
				try
				{
					if (!SnapshotFiles.HasRoom(_snapshotDirectory, new FileInfo(temporaryZipPath).Length))
					{
						failure = SnapshotFiles.RestoreNoRoomWords;
						Plugin.Log?.LogWarning(failure);
						return false;
					}
					File.Copy(temporaryZipPath, partial, true);
					File.Move(partial, path);
					id = candidate;
				}
				catch (Exception exception)
				{
					try { if (File.Exists(partial)) File.Delete(partial); } catch { }
					failure = Unexpected("World upload", exception);
					return false;
				}
			}
			return true;
		}

		// ------------------------------------------------------------------
		// Restoring
		// ------------------------------------------------------------------
		// A RESTORE IS STAGED, NOT APPLIED IN PLACE, AND THAT IS THE WHOLE POINT.
		//
		// The obvious implementation - swap the files in now, then end the process - was
		// written, shipped, and is silently a no-op. Measured on a real host: restore
		// answered 200, the pre-restore archive appeared, the files were swapped, and 0.84
		// seconds later the world on disk was the LIVE world again. Ending the process runs
		// Application.Quit, Unity runs the game's own SaveManager.OnApplicationQuit, and that
		// writes the in-memory world straight back over the files the restore had just put
		// there. Server.OnStopServer saves a third time, and AutoSaver can fire in the gap.
		// The customer is told the restore worked and their world is untouched - the worst
		// failure a backup feature can have, because it only shows up much later.
		//
		// So the swap happens where NOTHING holds a world in memory: at the START of the next
		// boot, before the world is loaded. The order:
		//   1. snapshot what is there now, so a restore is never a one-way door;
		//   2. extract into the PENDING directory, so a corrupt archive is caught before
		//      anything is replaced;
		//   3. reconcile the world NAME (see below);
		//   4. end the process - and it does not matter what the game saves on the way out;
		//   5. next boot: ApplyPending() swaps the staged tree in before the world loads.
		//
		// A restore that is staged but never applied is visible (`pending_restore` on
		// /status, and a loud log line), which is the honest state rather than a silent one.
		internal static bool Restore(string id, out string failure)
		{
			failure = null;
			string archivePath = ResolvePath(id);
			if (archivePath == null)
			{
				failure = "that snapshot does not exist on this server";
				return false;
			}

			lock (Sync)
			{
				// Extract first: a corrupt archive is caught before anything else happens.
				// Stage refuses, with nothing changed, when a folder the restore uses is a link,
				// and throws the staged folder away when the archive is bad or too big.
				string pending = PendingDirectory;
				try
				{
					if (!SnapshotFiles.Stage(archivePath, _instanceRoot, _snapshotDirectory, _saveDirectory, out failure))
					{
						if (failure == SnapshotFiles.LinkWords)
							Plugin.Log?.LogError("World restore refused: " + SnapshotFiles.LastLinkProblem + "; nothing was changed.");
						else if (failure == SnapshotFiles.UnexpectedWords)
							Plugin.Log?.LogError("World restore failed: " + SnapshotFiles.LastFailureDetail + "; nothing was changed.");
						else if (SnapshotFiles.LastRefusalDetail != null)
							Plugin.Log?.LogWarning("World restore refused: " + SnapshotFiles.LastRefusalDetail + "; nothing was changed.");
						return false;
					}
					if (!ReconcileWorldName(pending, out failure)) { Discard(pending); return false; }
				}
				catch (Exception exception)
				{
					failure = Unexpected("World restore", exception);
					Discard(pending);
					return false;
				}

				string preId;
				string preFailure;
				if (!Create("pre-restore", out preId, out preFailure))
				{
					// A world that cannot be saved is a world we cannot safely replace: without
					// the pre-restore copy the customer has no way back if the archive turns out
					// to be the wrong one.
					// A fixed owner sentence from the backup goes back as it is, not inside another sentence.
					failure = preFailure == SnapshotFiles.BackupNoRoomWords ? SnapshotFiles.RestoreNoRoomWords
						: preFailure == SnapshotFiles.UnexpectedWords || preFailure == SnapshotFiles.BackupLinkWords
						? preFailure
						: "the current world could not be backed up first (" + preFailure + ")";
					Discard(pending);
					return false;
				}

				try
				{
					// The marker last: it is what makes the next boot apply the staged world.
					File.WriteAllText(Path.Combine(pending, MarkerName), id);
				}
				catch (Exception exception)
				{
					failure = Unexpected("World restore", exception);
					Discard(pending);
					return false;
				}
			}

			_pendingId = id;
			Plugin.Log?.LogWarning("World restore from snapshot " + id + " is staged. Ending the process; the world is swapped in on the next start, before it is loaded.");
			return true;
		}

		// THE OTHER HALF OF Restore(), and it runs at boot before the world is loaded.
		//
		// Called from Plugin.Awake the moment the save directory and the world name are both
		// known and long before WorldLifecycle.LoadOrCreateWorld, so at the instant the files
		// are swapped there is no world in memory anywhere that could be written over them.
		internal static string ApplyPending()
		{
			if (!Ready) return null;
			string pending = PendingDirectory;
			string marker = Path.Combine(pending, MarkerName);
			if (!System.IO.Directory.Exists(pending) || !File.Exists(marker)) return null;

			string id;
			try { id = (File.ReadAllText(marker) ?? string.Empty).Trim(); }
			catch { id = string.Empty; }
			if (id.Length == 0) id = "(unnamed)";

			WorldSwapResult result;
			string swapFailure;
			try
			{
				// Links before anything moves, even the rename inside the staged folder below.
				// WorldSwap.Apply checks again right before each of its own moves.
				string link = SnapshotFiles.RestoreLinkProblem(_instanceRoot, _snapshotDirectory, _saveDirectory);
				if (link != null)
				{
					Plugin.Log?.LogError("A staged world restore (" + id + ") could not be applied: " + link +
						". The world on disk has NOT been changed and the staged files have been left where they are.");
					_pendingId = id;
					return null;
				}
				// The marker stays until the swap has worked, so a swap that fails is tried again at
				// the next start instead of being forgotten with its staged files.
				// Re-run the reconcile against the world name THIS boot is configured for. The
				// panel can change the world name between the restore being staged and the
				// server coming back, and a staged file named for the old world would restore
				// into a world nothing loads - which looks exactly like the bug this whole
				// mechanism exists to fix.
				string failure;
				if (!ReconcileWorldName(pending, out failure))
				{
					Plugin.Log?.LogError("A staged world restore (" + id + ") could not be applied: " + failure +
						". The world on disk has NOT been changed and the staged files have been left in " + pending + ".");
					_pendingId = id;
					return null;
				}
				result = WorldSwap.Apply(pending, _saveDirectory, out swapFailure);
			}
			catch (Exception exception)
			{
				Plugin.Log?.LogError("A staged world restore (" + id + ") could not be applied: " +
					exception.GetType().Name + ": " + exception.Message + ". The world on disk has NOT been changed.");
				_pendingId = id;
				return null;
			}
			if (result == WorldSwapResult.Untouched)
			{
				Plugin.Log?.LogError("A staged world restore (" + id + ") could not be applied: " + swapFailure +
					". The world on disk has NOT been changed; the restore is tried again at the next start.");
				_pendingId = id;
				return null;
			}
			if (result == WorldSwapResult.Broken)
			{
				_pendingId = id;
				BrokenRestore = "a world restore (" + id + ") failed part way: " + swapFailure +
					". Hosting now would create an empty world over it. The world from before the restore is also in the newest pre-restore snapshot";
				Plugin.Log?.LogError("A staged world restore " + BrokenRestore + ".");
				return null;
			}
			try { File.Delete(marker); } catch { }
			Discard(pending);
			_pendingId = string.Empty;
			Plugin.Log?.LogWarning("World restored from snapshot " + id + " before loading. This server is now running the restored world.");
			return id;
		}

		// Non-empty while a restore has been staged and not yet applied. Published on /status
		// so a restore that is waiting for a start the supervisor never made is visible to the
		// panel rather than being a world that quietly did not change.
		// Set when a staged restore failed part way and the save folder may hold neither world.
		// Plugin refuses to host while it is set (see ApplyPending).
		internal static string BrokenRestore { get; private set; }

		internal static string PendingRestoreId
		{
			get { return _pendingId ?? string.Empty; }
		}

		private static string PendingDirectory
		{
			get { return SnapshotFiles.PendingDirectory(_snapshotDirectory); }
		}

		private static void Discard(string directory)
		{
			SnapshotFiles.Discard(directory);
		}

		// The owner never gets an exception's text, which can carry the server's paths (Security,
		// 2026-11-19): it goes to the host log, and the owner gets the fixed sentence.
		private static string Unexpected(string what, Exception exception)
		{
			Plugin.Log?.LogError(what + " failed: " + exception.GetType().Name + ": " + exception.Message + "; nothing was changed.");
			return SnapshotFiles.UnexpectedWords;
		}

		// Nothing is written into or deleted from a snapshot store that is a link. The owner gets the
		// approved sentence; which folder it was goes to the host log.
		private static string StoreLinkProblem()
		{
			string words = SnapshotFiles.StoreLinkProblem(_instanceRoot, _snapshotDirectory);
			if (words != null)
				Plugin.Log?.LogError("World backups refused: " + SnapshotFiles.LastLinkProblem + "; nothing was changed.");
			return words;
		}

		// Called by the HTTP layer AFTER the response has been written, so the launcher sees
		// its 200 rather than a dropped connection.
		internal static void EndProcessForRestore()
		{
			Thread thread = new Thread(() =>
			{
				try { Thread.Sleep(750); } catch { }
				string ignored;
				MainThread.Run(() => UnityEngine.Application.Quit(0), 5000, out ignored);
				try { Thread.Sleep(15000); } catch { }
				// Application.Quit is a request, and a batch-mode player with a stuck scene has
				// been seen to ignore it. A restore that leaves the old world running is worse
				// than an abrupt exit, because the next autosave writes the world we just
				// replaced back over the restored one.
				try { System.Diagnostics.Process.GetCurrentProcess().Kill(); } catch { }
			});
			thread.IsBackground = true;
			thread.Name = "Driftwood.RestoreExit";
			thread.Start();
		}

		// THE TRAP THIS FUNCTION EXISTS FOR. The world the server loads is Saves\<WorldName>.txt
		// and WorldName comes from the panel, not from the archive. Restore somebody's
		// "MyIsland.txt" onto a server configured for "Driftwood" and the files land, the
		// server starts, finds no Driftwood.txt, CREATES AN EMPTY ONE - and the customer is
		// looking at a brand new world having just been told the restore succeeded.
		private static bool ReconcileWorldName(string staging, out string failure)
		{
			failure = null;
			if (_worldName.Length == 0) return true;
			string target = _worldName + ".txt";
			string targetPath = Path.Combine(staging, target);
			if (File.Exists(targetPath)) return true;

			List<string> worlds = new List<string>();
			foreach (string file in System.IO.Directory.GetFiles(staging, "*.txt"))
			{
				// local.txt is the single-player/client save the game keeps beside the server
				// worlds. It is never the world a dedicated server loads.
				if (string.Equals(Path.GetFileName(file), "local.txt", StringComparison.OrdinalIgnoreCase)) continue;
				worlds.Add(file);
			}

			if (worlds.Count == 1)
			{
				string from = Path.GetFileName(worlds[0]);
				File.Move(worlds[0], targetPath);
				Plugin.Log?.LogWarning("The imported world was named \"" + from +
					"\" and this server loads \"" + target + "\"; it has been renamed so the restore actually takes effect.");
				return true;
			}

			failure = worlds.Count == 0
				? "that archive contains no world file"
				: "that archive contains " + worlds.Count + " worlds and none of them is \"" + target +
					"\", so this server cannot tell which one to load";
			return false;
		}

		// ------------------------------------------------------------------
		// Zip helpers
		// ------------------------------------------------------------------
		private static void ZipDirectory(string sourceDirectory, string destinationZip)
		{
			using (FileStream stream = new FileStream(destinationZip, FileMode.Create, FileAccess.Write, FileShare.None))
			using (ZipArchive archive = new ZipArchive(stream, ZipArchiveMode.Create))
			{
				foreach (string file in System.IO.Directory.GetFiles(sourceDirectory))
				{
					archive.CreateEntryFromFile(file, Path.GetFileName(file), CompressionLevel.Optimal);
				}
			}
		}

		// ------------------------------------------------------------------
		// Bookkeeping
		// ------------------------------------------------------------------
		private static string NewId(string reason)
		{
			string safe = string.Empty;
			foreach (char c in reason ?? string.Empty)
			{
				if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-') safe += c;
				else if (c >= 'A' && c <= 'Z') safe += char.ToLowerInvariant(c);
			}
			if (safe.Length == 0) safe = "manual";
			if (safe.Length > 16) safe = safe.Substring(0, 16);
			return "driftwood-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) +
				"-" + safe + "-" + Guid.NewGuid().ToString("N").Substring(0, 6);
		}

		private static string CachedHash(FileInfo info)
		{
			string key = info.FullName;
			string size = info.Length.ToString(CultureInfo.InvariantCulture);
			string stamp = info.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture);
			lock (HashCache)
			{
				string[] cached;
				if (HashCache.TryGetValue(key, out cached) && cached[0] == size && cached[1] == stamp)
				{
					return cached[2];
				}
			}
			string hash = FileHash(info.FullName);
			lock (HashCache)
			{
				if (HashCache.Count > 256) HashCache.Clear();
				HashCache[key] = new[] { size, stamp, hash };
			}
			return hash;
		}

		private static string FileHash(string path)
		{
			try
			{
				using (SHA256 sha = SHA256.Create())
				using (FileStream stream = File.OpenRead(path))
				{
					return ApiSignature.HexEncode(sha.ComputeHash(stream));
				}
			}
			catch { return string.Empty; }
		}

		private static long ToUnix(DateTime utc)
		{
			return (long)(utc - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
		}
	}

}
