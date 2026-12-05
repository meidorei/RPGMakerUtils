using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace RPGMakerUtils.Resources
{
    internal static class LegacyGameBackup
    {
        private sealed class Original
        {
            internal string Path, Temp, Hash;
        }

        internal static GameOperationResult Restore(GameBackupLayout layout)
        {
            string scratch = GameFileTransaction.CreateWorkspace(layout, "legacy");
            var originals = new Dictionary<string, Original>(GameBackupLayout.Names);
            var missing = new List<string>();
            int restored = 0;
            try
            {
                foreach (string archive in layout.PrimaryArchives())
                {
                    if (!File.Exists(layout.Resolve(archive))) { missing.Add(archive); continue; }
                    try { ReadArchive(layout, archive, scratch, originals); }
                    catch (Exception ex) { throw new InvalidDataException("读取旧备份 " + archive + " 失败：" + ex.Message, ex); }
                }
                if (originals.Count == 0) throw new InvalidDataException("旧备份没有可恢复的文件。");
                if (layout.Feature == GameFeature.Translation && Directory.Exists(layout.Resolve("data")))
                    missing.AddRange(layout.DataFiles().Where(file => !originals.ContainsKey(file)));

                var failures = new List<string>();
                foreach (var file in originals.Values)
                {
                    try
                    {
                        GameFileTransaction.RestoreOriginal(file.Temp, layout.Resolve(file.Path), file.Hash);
                        restored++;
                    }
                    catch (Exception ex) { failures.Add(file.Path + "：" + ex.Message); }
                }
                if (failures.Count != 0)
                    throw new IOException("下列文件还原失败，旧备份已保留：\n" + string.Join("\n", failures));
            }
            catch (Exception ex)
            {
                throw new IOException(ex.Message + "\n已核实还原 " + restored + " 个文件。", ex);
            }
            finally { GameFileTransaction.RemoveWorkspace(scratch); GameFileTransaction.RemoveEmpty(layout.Storage); }

            string message = "已从旧备份还原 " + restored + " 个文件。";
            if (missing.Count != 0)
                return new GameOperationResult(message + "\n旧备份缺少以下文件或备份包，已保留 ZIP：\n" + string.Join("\n", missing), false);

            foreach (var archive in layout.PrimaryArchives().Reverse()) File.Delete(layout.Resolve(archive));
            if (layout.Feature != GameFeature.Translation)
                message += "\n旧备份未记录附属文件的来源，现有附属文件已保留。";
            return new GameOperationResult(message);
        }

        private static void ReadArchive(GameBackupLayout layout, string archive, string scratch, Dictionary<string, Original> originals)
        {
            int count = 0;
            using (var stream = File.OpenRead(layout.Resolve(archive)))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Read, true))
            {
                // Framework 4.8 exposes no public entry CRC. Old backups have no SHA-256 manifest.
                var checksums = ZipIntegrity.ReadChecksums(stream, zip.Entries.Count);
                for (int i = 0; i < zip.Entries.Count; i++)
                {
                    var entry = zip.Entries[i];
                    string name = entry.FullName.Replace('\\', '/');
                    if (name.EndsWith("/")) continue;
                    name = GameBackupLayout.Relative(name);
                    string path;
                    if (archive == "data.zip" && GameBackupLayout.StartsWith(name, "data/")) path = name;
                    else if (archive != "data.zip" && GameBackupLayout.Names.Equals(name, Path.GetFileName(layout.Primary))) path = layout.Primary;
                    else throw new InvalidDataException("不符合旧备份布局的条目：" + name);
                    layout.Resolve(path);
                    if (originals.ContainsKey(path)) throw new InvalidDataException("重复的备份文件：" + path);
                    string temp = Path.Combine(scratch, originals.Count.ToString(CultureInfo.InvariantCulture));
                    using (var input = entry.Open())
                    using (var output = File.Open(temp, FileMode.CreateNew, FileAccess.Write))
                        if (ZipIntegrity.Copy(input, output) != checksums[i] || output.Length != entry.Length)
                            throw new InvalidDataException("条目内容校验失败：" + path);
                    originals.Add(path, new Original { Path = path, Temp = temp, Hash = GameBackupLayout.Digest(temp) });
                    count++;
                }
            }
            if (count == 0) throw new InvalidDataException("压缩包为空。");
        }
    }

    internal static class ZipIntegrity
    {
        private static readonly uint[] Table = BuildTable();

        private static uint[] BuildTable()
        {
            var table = new uint[256];
            for (uint i = 0; i < table.Length; i++)
            {
                uint value = i;
                for (int bit = 0; bit < 8; bit++)
                    value = (value & 1) == 0 ? value >> 1 : (value >> 1) ^ 0xEDB88320u;
                table[i] = value;
            }
            return table;
        }

        internal static uint Copy(Stream input, Stream output)
        {
            uint crc = uint.MaxValue;
            byte[] buffer = new byte[81920];
            int read;
            while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
            {
                for (int i = 0; i < read; i++) crc = Table[(crc ^ buffer[i]) & 255] ^ (crc >> 8);
                output.Write(buffer, 0, read);
            }
            return ~crc;
        }

        internal static uint[] ReadChecksums(Stream stream, int count)
        {
            using (var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, true))
            {
                // The EOCD has a fixed 22-byte portion and an optional 16-bit comment.
                int tailLength = (int)Math.Min(stream.Length, 22 + ushort.MaxValue);
                stream.Position = stream.Length - tailLength;
                var tail = reader.ReadBytes(tailLength);
                int end = tail.Length - 22;
                while (end >= 0 && (BitConverter.ToUInt32(tail, end) != 0x06054b50 ||
                    end + 22 + BitConverter.ToUInt16(tail, end + 20) != tail.Length)) end--;
                if (end < 0) throw new InvalidDataException("缺少 ZIP 目录结束记录。");
                long offset = BitConverter.ToUInt32(tail, end + 16);
                if (offset == uint.MaxValue)
                {
                    stream.Position = stream.Length - tailLength + end - 20;
                    if (reader.ReadUInt32() != 0x07064b50) throw new InvalidDataException("ZIP64 目录定位失败。");
                    reader.ReadUInt32();
                    long zip64 = reader.ReadInt64();
                    stream.Position = zip64;
                    if (reader.ReadUInt32() != 0x06064b50) throw new InvalidDataException("ZIP64 目录无效。");
                    stream.Position = zip64 + 48;
                    offset = reader.ReadInt64();
                }
                stream.Position = offset;
                var result = new uint[count];
                for (int i = 0; i < count; i++)
                {
                    long start = stream.Position;
                    if (reader.ReadUInt32() != 0x02014b50) throw new InvalidDataException("ZIP 条目目录无效。");
                    stream.Position = start + 16;
                    result[i] = reader.ReadUInt32();
                    stream.Position = start + 28;
                    int extra = reader.ReadUInt16() + reader.ReadUInt16() + reader.ReadUInt16();
                    stream.Position = start + 46 + extra;
                }
                return result;
            }
        }
    }
}
