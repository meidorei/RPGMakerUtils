using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace RPGMakerUtils.Resources
{
    internal sealed class GameOperationResult
    {
        internal readonly string Message;
        internal readonly bool Complete;
        internal GameOperationResult(string message, bool complete = true) { Message = message; Complete = complete; }
    }

    internal sealed class GameFileTransaction
    {
        private readonly GameBackupLayout layout;

        internal GameFileTransaction(string root, GameFeature feature) { layout = new GameBackupLayout(root, feature); }

        internal static bool Available(string root, GameFeature feature, bool restore)
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return false;
            try
            {
                var location = new GameBackupLayout(root, feature);
                return restore ? location.HasBackup() : location.CanApply();
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        internal GameOperationResult Apply(IList<GameFileChange> changes, Action<string> applied = null)
        {
            return WithGameLock(layout.Root, () =>
            {
                if (!layout.CanApply()) throw new IOException("当前功能已有备份，请先回退。");
                string stage = CreateWorkspace(layout, "prepare");
                try
                {
                    GameBackup backup;
                    try
                    {
                        backup = GameBackup.Prepare(layout, stage, changes);
                        Directory.Move(stage, layout.Operation);
                    }
                    catch (Exception ex) { throw new IOException("准备备份或写入文件失败，游戏文件尚未改动。\n" + ex.Message, ex); }
                    try
                    {
                        foreach (string archive in layout.PrimaryArchives())
                            File.Move(LocalArchive(archive), layout.Resolve(archive));
                        foreach (var file in backup.Files.Where(f => f.Target))
                        {
                            ApplyOne(file);
                            applied?.Invoke(file.Path);
                        }
                    }
                    catch (Exception error)
                    {
                        GameOperationResult recovered;
                        try { recovered = Recover(backup); }
                        catch (Exception recoveryError)
                        {
                            throw new IOException(error.Message + "\n自动回退未完成，备份已保留。请重试回退。\n" + recoveryError.Message, error);
                        }
                        throw new IOException(error.Message + "\n已自动回退。" + recovered.Message, error);
                    }
                    return new GameOperationResult("写入完成，共 " + changes.Count + " 个文件。");
                }
                finally { RemoveWorkspace(stage); RemoveEmpty(layout.Storage); }
            });
        }

        internal GameOperationResult Restore()
        {
            return WithGameLock(layout.Root, () =>
            {
                if (!layout.HasBackup()) throw new IOException("找不到属于此功能的备份。");
                if (!Directory.Exists(layout.Operation)) return LegacyGameBackup.Restore(layout);
                return Recover(GameBackup.Load(layout));
            });
        }

        private void ApplyOne(BackupFile file)
        {
            try
            {
                string path = layout.Resolve(file.Path);
                if (file.OriginalHash != null && GameBackupLayout.Digest(path) != file.OriginalHash)
                    throw new IOException("原件在备份后发生了变化。");
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string pending = GameBackup.Pending(layout.Operation, file);
                // Moving the staged file also records a committed write across a restart.
                if (file.OriginalHash == null) File.Move(pending, path);
                else File.Replace(pending, path, null);
            }
            catch (Exception ex) { throw new IOException("写入 " + file.Path + " 失败：" + ex.Message, ex); }
        }

        private GameOperationResult Recover(GameBackup backup)
        {
            string scratch = CreateWorkspace(layout, "restore");
            int restored = 0, removed = 0;
            try
            {
                // Read and validate every archive before replacing even the first live file.
                backup.Verify(layout.Operation, scratch);
                var failures = new List<string>();
                foreach (var file in backup.Files.Where(f => f.Target))
                {
                    try
                    {
                        if (File.Exists(GameBackup.Pending(layout.Operation, file))) continue;
                        string destination = layout.Resolve(file.Path);
                        if (file.OriginalHash == null)
                        {
                            if (Directory.Exists(destination)) throw new IOException("目标现在是目录。");
                            if (File.Exists(destination))
                            {
                                if (GameBackupLayout.Digest(destination) != file.InstalledHash)
                                    throw new IOException("新增文件已被修改，请先保存或移走该文件。");
                                File.Delete(destination);
                                removed++;
                            }
                        }
                        else
                        {
                            RestoreOriginal(Path.Combine(scratch, file.Slot), destination, file.OriginalHash);
                            restored++;
                        }
                    }
                    catch (Exception ex)
                    {
                        failures.Add(file.Path + "：" + ex.Message);
                    }
                }
                if (failures.Count != 0)
                    throw new IOException("已核实 " + restored + " 个原件，已清理 " + removed + " 个新增文件。下列文件还原失败，备份已保留：\n" + string.Join("\n", failures));
                foreach (string dir in backup.NewDirectories.OrderByDescending(d => d.Length))
                    RemoveEmpty(layout.Resolve(dir));
            }
            finally { RemoveWorkspace(scratch); }
            return FinishRestore(backup, restored, removed);
        }

        private GameOperationResult FinishRestore(GameBackup backup, int restored, int removed)
        {
            // Move published ZIPs back first. If cleanup is interrupted they are still discoverable.
            foreach (var archive in layout.PrimaryArchives())
                if (!File.Exists(LocalArchive(archive))) File.Move(layout.Resolve(archive), LocalArchive(archive));
            string retired = Path.Combine(layout.Storage, "restored-" + Guid.NewGuid().ToString("N"));
            Directory.Move(layout.Operation, retired);
            string message = "已还原 " + restored + " 个原件，清理 " + removed + " 个本次新增的文件。";
            // An active backup can contain a user's own notes. Only discard files we created.
            try
            {
                foreach (var archive in layout.PrimaryArchives())
                    File.Delete(GameBackupLayout.Under(retired, Path.GetFileName(archive)));
                if (backup.Files.Any(f => f.OriginalHash != null && layout.ArchiveFor(f.Path) == GameBackupLayout.Extras))
                    File.Delete(GameBackupLayout.Under(retired, GameBackupLayout.Extras));
                foreach (var file in backup.Files.Where(f => f.Target)) File.Delete(GameBackup.Pending(retired, file));
                RemoveEmpty(GameBackupLayout.Under(retired, "pending"));
                File.Delete(GameBackupLayout.Under(retired, "manifest.xml"));
                File.Delete(GameBackupLayout.Under(retired, "manifest.sha256"));
                RemoveEmpty(retired);
                RemoveEmpty(layout.Storage);
                if (Directory.Exists(retired)) message += "\n备份目录中的其他文件已保留在 " + retired;
            }
            catch (IOException ex) { message += "\n剩余备份文件位于 " + retired + "：" + ex.Message; }
            catch (UnauthorizedAccessException ex) { message += "\n剩余备份文件位于 " + retired + "：" + ex.Message; }
            return new GameOperationResult(message);
        }

        internal static void RestoreOriginal(string staged, string destination, string expectedHash)
        {
            if (File.Exists(destination) && GameBackupLayout.Digest(destination) == expectedHash) return;
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            if (File.Exists(destination)) File.Replace(staged, destination, null);
            else File.Move(staged, destination);
            if (GameBackupLayout.Digest(destination) != expectedHash)
                throw new IOException("还原后 SHA-256 校验失败：" + destination);
        }

        private string LocalArchive(string archive)
        {
            return GameBackupLayout.Under(layout.Operation, Path.GetFileName(archive));
        }

        internal static string CreateWorkspace(GameBackupLayout layout, string purpose)
        {
            string path = Path.Combine(layout.Storage, purpose + "-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }

        // Only private, uniquely named staging directories can be removed recursively.
        internal static void RemoveWorkspace(string path) => DeleteDirectory(path, true);

        internal static void RemoveEmpty(string directory) => DeleteDirectory(directory, false);

        private static void DeleteDirectory(string path, bool recursive)
        {
            if (!Directory.Exists(path)) return;
            const int sharingViolation = 32, lockViolation = 33, directoryNotEmpty = 145;
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    if (!recursive && Directory.EnumerateFileSystemEntries(path).Any()) return;
                    Directory.Delete(path, recursive);
                    return;
                }
                catch (DirectoryNotFoundException) { return; }
                catch (IOException ex) when (attempt < 6)
                {
                    int error = ex.HResult & 0xffff;
                    if (error != sharingViolation && error != lockViolation && error != directoryNotEmpty) throw;
                    // Wait for briefly held files and pending Windows deletions before removing the directory.
                    Thread.Sleep(50 * (attempt + 1));
                }
            }
        }

        internal static T WithGameLock<T>(string root, Func<T> operation)
        {
            string key;
            using (var input = new MemoryStream(Encoding.UTF8.GetBytes(Path.GetFullPath(root).TrimEnd('\\', '/').ToUpperInvariant())))
                key = GameBackupLayout.Digest(input);
            using (var mutex = new Mutex(false, "RPGMakerUtils-" + key))
            {
                bool acquired;
                try { acquired = mutex.WaitOne(0); }
                catch (AbandonedMutexException) { acquired = true; }
                if (!acquired) throw new IOException("另一个操作正在使用这个游戏目录。");
                try { return operation(); }
                finally { mutex.ReleaseMutex(); }
            }
        }
    }
}
