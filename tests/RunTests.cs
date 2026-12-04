using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace SuperSecretedDrive
{
    internal static class RunTests
    {
        private static int _passed;
        private static int _failed;

        private static int Main()
        {
            Console.WriteLine("=== Super Sensitive Drive (SSD) Verification Suite ===");
            Console.WriteLine("Process bitness: {0}-bit", IntPtr.Size * 8);
            Console.WriteLine();

            Run("WinFsp ABI Struct Sizes", TestWinFspStructSizes);
            Run("FileGenerator Exact Total Sizes (MB/GB/TB)", TestFileGeneratorExactSizes);
            Run("FileGenerator Unique & Valid Names (All Modes)", TestFileGeneratorNames);
            Run("ContentGenerator Determinism & Unaligned Reads", TestContentGeneratorDeterminism);
            Run("ContentGenerator Multi-TB 64-bit Offset Read", TestContentGeneratorLargeOffset);
            Run("ContentGenerator Throughput Benchmark", TestContentGeneratorThroughput);
            Run("VirtualDriveHost Callbacks (Open/Read/Info/Security)", TestVirtualDriveHostCallbacks);

            Console.WriteLine();
            Console.WriteLine("Results: {0} passed, {1} failed", _passed, _failed);
            return _failed == 0 ? 0 : 1;
        }

        private static void Run(string name, Action test)
        {
            try
            {
                test();
                _passed++;
                Console.WriteLine("[PASS] " + name);
            }
            catch (Exception ex)
            {
                _failed++;
                Console.WriteLine("[FAIL] " + name + " -> " + ex.Message);
            }
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new Exception("Assertion failed: " + message);
        }

        private static void TestWinFspStructSizes()
        {
            int fileInfoSize = Marshal.SizeOf(typeof(WinFspNative.FspFileInfo));
            int dirHeaderSize = Marshal.SizeOf(typeof(WinFspNative.FspDirInfoHeader));
            int volInfoSize = Marshal.SizeOf(typeof(WinFspNative.FspVolumeInfo));
            int volParamsSize = Marshal.SizeOf(typeof(WinFspNative.FspVolumeParams));

            Assert(fileInfoSize == 72, "FspFileInfo expected 72 bytes, got " + fileInfoSize);
            Assert(dirHeaderSize == 104, "FspDirInfoHeader expected 104 bytes, got " + dirHeaderSize);
            Assert(volInfoSize == 88, "FspVolumeInfo expected 88 bytes, got " + volInfoSize);
            Assert(volParamsSize == 504, "FspVolumeParams expected 504 bytes, got " + volParamsSize);
        }

        private static void TestFileGeneratorExactSizes()
        {
            DriveConfig[] configs =
            {
                new DriveConfig { FileCount = 1, TotalSizeValue = 50, TotalSizeUnit = SizeUnit.MB, Seed = 101 },
                new DriveConfig { FileCount = 50, TotalSizeValue = 10, TotalSizeUnit = SizeUnit.GB, Seed = 202 },
                new DriveConfig { FileCount = 200, TotalSizeValue = 2.5, TotalSizeUnit = SizeUnit.TB, Seed = 303 },
                new DriveConfig { FileCount = 1000, TotalSizeValue = 512, TotalSizeUnit = SizeUnit.MB, Seed = 404 }
            };

            foreach (DriveConfig cfg in configs)
            {
                VirtualFileEntry[] files = FileGenerator.GenerateFiles(cfg);
                Assert(files.Length == cfg.FileCount, "Unexpected file count");

                ulong sum = 0;
                ulong min = ulong.MaxValue;
                ulong max = 0;
                for (int i = 0; i < files.Length; i++)
                {
                    Assert(files[i].Size > 0, "File size must be > 0");
                    sum += files[i].Size;
                    if (files[i].Size < min) min = files[i].Size;
                    if (files[i].Size > max) max = files[i].Size;
                }

                Assert(sum == cfg.TotalSizeBytes,
                    string.Format("Total size mismatch: expected {0}, got {1}", cfg.TotalSizeBytes, sum));

                if (cfg.FileCount > 1)
                {
                    Assert(max > min, "Expected differing file sizes across virtual files");
                }
            }
        }

        private static void TestFileGeneratorNames()
        {
            char[] invalidChars = Path.GetInvalidFileNameChars();
            FilenameType[] types = { FilenameType.Random, FilenameType.FakePrivateDocuments, FilenameType.MixOfBoth };

            foreach (FilenameType ft in types)
            {
                DriveConfig cfg = new DriveConfig
                {
                    FileCount = 1500,
                    FilenameType = ft,
                    TotalSizeValue = 1,
                    TotalSizeUnit = SizeUnit.GB,
                    Seed = 777
                };

                VirtualFileEntry[] files = FileGenerator.GenerateFiles(cfg);
                HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                for (int i = 0; i < files.Length; i++)
                {
                    string name = files[i].Name;
                    Assert(!string.IsNullOrEmpty(name), "Empty filename");
                    Assert(name.IndexOfAny(invalidChars) < 0, "Invalid filename char in: " + name);
                    Assert(seen.Add(name), "Duplicate filename: " + name);

                    if (i > 0)
                    {
                        Assert(StringComparer.OrdinalIgnoreCase.Compare(files[i - 1].Name, name) < 0,
                            "Files must be sorted case-insensitively for WinFsp ReadDirectory Marker");
                    }
                }
            }
        }

        private static void TestContentGeneratorDeterminism()
        {
            FileContentMode[] modes = { FileContentMode.TotallyRandom, FileContentMode.PissTake, FileContentMode.HeaderThenRandom };

            foreach (FileContentMode mode in modes)
            {
                for (int variant = 0; variant < ContentGenerator.PissTakeVariantCount; variant++)
                {
                    VirtualFileEntry file = new VirtualFileEntry
                    {
                        Name = "Secret_Document_" + variant + ".txt",
                        Size = 1024UL * 1024UL * 100UL,
                        Seed = 0x123456789ABCDEF0UL + (ulong)variant,
                        ContentMode = mode,
                        PissTakeVariant = variant
                    };

                    const int totalLen = 16384;
                    byte[] full = new byte[totalLen];
                    ContentGenerator.FillBuffer(file, 0UL, full, 0, totalLen);

                    // Read in awkward 137-byte unaligned chunks and compare byte-for-byte
                    byte[] chunked = new byte[totalLen];
                    int pos = 0;
                    while (pos < totalLen)
                    {
                        int step = Math.Min(137, totalLen - pos);
                        ContentGenerator.FillBuffer(file, (ulong)pos, chunked, pos, step);
                        pos += step;
                    }

                    for (int i = 0; i < totalLen; i++)
                    {
                        if (full[i] != chunked[i])
                        {
                            throw new Exception(string.Format(
                                "Determinism mismatch in mode={0} variant={1} at byte {2}: {3} != {4}",
                                mode, variant, i, full[i], chunked[i]));
                        }
                    }

                    if (mode == FileContentMode.PissTake)
                    {
                        string text = Encoding.UTF8.GetString(full, 0, 512);
                        Assert(!string.IsNullOrWhiteSpace(text), "PissTake output should not be empty");
                    }
                }
            }
        }

        private static void TestContentGeneratorLargeOffset()
        {
            VirtualFileEntry hugeFile = new VirtualFileEntry
            {
                Name = "Huge_2TB_Archive.bin",
                Size = 2UL * 1024UL * 1024UL * 1024UL * 1024UL,
                Seed = 0xCAFEBABEDEADBEEFUL,
                ContentMode = FileContentMode.PissTake,
                PissTakeVariant = 0
            };

            ulong offset = 1500UL * 1024UL * 1024UL * 1024UL + 123UL; // ~1.5 TB + unaligned
            byte[] buf1 = new byte[4096];
            byte[] buf2 = new byte[4096];
            ContentGenerator.FillBuffer(hugeFile, offset, buf1, 0, buf1.Length);
            ContentGenerator.FillBuffer(hugeFile, offset, buf2, 0, buf2.Length);

            for (int i = 0; i < buf1.Length; i++)
            {
                Assert(buf1[i] == buf2[i], "Large offset read not deterministic");
            }
            string snippet = Encoding.ASCII.GetString(buf1);
            Assert(snippet.Contains("TB") || snippet.Contains("SECRET_FACT"), "Expected prank text at 1.5 TB offset");
        }

        private static void TestContentGeneratorThroughput()
        {
            VirtualFileEntry file = new VirtualFileEntry
            {
                Name = "bench.bin",
                Size = 1024UL * 1024UL * 1024UL,
                Seed = 99999UL,
                ContentMode = FileContentMode.TotallyRandom
            };

            byte[] buf = new byte[65536];
            const int iterations = 256; // 16 MB
            Stopwatch sw = Stopwatch.StartNew();
            for (int i = 0; i < iterations; i++)
            {
                ContentGenerator.FillBuffer(file, (ulong)i * (ulong)buf.Length, buf, 0, buf.Length);
            }
            sw.Stop();
            double mbPerSec = (16.0 / Math.Max(0.001, sw.Elapsed.TotalSeconds));
            Console.WriteLine("       -> Random generator speed: {0:0.0} MB/s", mbPerSec);
            Assert(mbPerSec > 50.0, "Generator unexpectedly slow: " + mbPerSec + " MB/s");
        }

        private static void TestVirtualDriveHostCallbacks()
        {
            DriveConfig cfg = new DriveConfig
            {
                FileCount = 25,
                FilenameType = FilenameType.FakePrivateDocuments,
                TotalSizeValue = 5,
                TotalSizeUnit = SizeUnit.GB,
                ContentType = ContentType.MixOfBoth,
                DriveLetter = "S:",
                Seed = 12345
            };

            using (VirtualDriveHost host = new VirtualDriveHost(cfg))
            {
                // 1. GetVolumeInfo
                IntPtr volPtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WinFspNative.FspVolumeInfo)));
                try
                {
                    uint st = host.OnGetVolumeInfo(IntPtr.Zero, volPtr);
                    Assert(st == WinFspNative.STATUS_SUCCESS, "GetVolumeInfo failed");
                    WinFspNative.FspVolumeInfo vol = (WinFspNative.FspVolumeInfo)Marshal.PtrToStructure(volPtr, typeof(WinFspNative.FspVolumeInfo));
                    Assert(vol.TotalSize >= cfg.TotalSizeBytes, "Volume TotalSize too small");
                    Assert(vol.FreeSize == 0UL, "Read-only volume FreeSize must be 0");
                }
                finally
                {
                    Marshal.FreeHGlobal(volPtr);
                }

                // 2. Open root and open file
                IntPtr fileInfoPtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WinFspNative.FspFileInfo)));
                try
                {
                    IntPtr rootCtx;
                    uint stRoot = host.OnOpen(IntPtr.Zero, "\\", 0u, 0u, out rootCtx, fileInfoPtr);
                    Assert(stRoot == WinFspNative.STATUS_SUCCESS, "Open root failed");
                    Assert(rootCtx.ToInt32() == 1, "Root context expected 1");

                    IntPtr badCtx;
                    uint stNotFound = host.OnOpen(IntPtr.Zero, "\\DoesNotExist.txt", 0u, 0u, out badCtx, fileInfoPtr);
                    Assert(stNotFound == WinFspNative.STATUS_OBJECT_NAME_NOT_FOUND, "Expected OBJECT_NAME_NOT_FOUND");

                    VirtualFileEntry first = host.Files[0];
                    IntPtr fileCtx;
                    uint stFile = host.OnOpen(IntPtr.Zero, "\\" + first.Name, 0u, 0u, out fileCtx, fileInfoPtr);
                    Assert(stFile == WinFspNative.STATUS_SUCCESS, "Open first file failed");

                    WinFspNative.FspFileInfo info = (WinFspNative.FspFileInfo)Marshal.PtrToStructure(fileInfoPtr, typeof(WinFspNative.FspFileInfo));
                    Assert((info.FileAttributes & WinFspNative.FILE_ATTRIBUTE_READONLY) != 0, "File must be read-only");
                    Assert(info.FileSize == first.Size, "FileSize mismatch");

                    // 3. Read from file
                    IntPtr readBuf = Marshal.AllocHGlobal(4096);
                    try
                    {
                        uint transferred;
                        uint stRead = host.OnRead(IntPtr.Zero, fileCtx, readBuf, 0UL, 4096u, out transferred);
                        Assert(stRead == WinFspNative.STATUS_SUCCESS, "OnRead failed");
                        Assert(transferred == Math.Min(4096u, (uint)Math.Min(first.Size, uint.MaxValue)), "Unexpected bytesTransferred");
                        Assert(host.TotalBytesGenerated == transferred, "Telemetry bytes mismatch");
                        Assert(host.TotalReadOps == 1, "Telemetry read ops mismatch");

                        uint eofTransferred;
                        uint stEof = host.OnRead(IntPtr.Zero, fileCtx, readBuf, first.Size, 4096u, out eofTransferred);
                        Assert(stEof == WinFspNative.STATUS_END_OF_FILE, "Expected STATUS_END_OF_FILE");
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(readBuf);
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(fileInfoPtr);
                }

                // 4. Security descriptor query
                IntPtr sdSizePtr = Marshal.AllocHGlobal(IntPtr.Size);
                try
                {
                    Marshal.WriteIntPtr(sdSizePtr, IntPtr.Zero);
                    uint stSec = host.OnGetSecurityByName(IntPtr.Zero, "\\", IntPtr.Zero, IntPtr.Zero, sdSizePtr);
                    Assert(stSec == WinFspNative.STATUS_SUCCESS, "Expected STATUS_SUCCESS when SecurityDescriptor is NULL");
                    long needed = Marshal.ReadIntPtr(sdSizePtr).ToInt64();
                    Assert(needed > 0, "Security descriptor size must be > 0");
                }
                finally
                {
                    Marshal.FreeHGlobal(sdSizePtr);
                }
            }
        }
    }
}
