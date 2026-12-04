using System;

namespace SuperSecretedDrive
{
    public enum FilenameType
    {
        Random,
        FakePrivateDocuments,
        MixOfBoth
    }

    public enum SizeUnit
    {
        MB,
        GB,
        TB
    }

    public enum ContentType
    {
        TotallyRandom,
        PissTake,
        MixOfBoth
    }

    public enum FileContentMode
    {
        TotallyRandom,
        PissTake,
        HeaderThenRandom
    }

    public sealed class DriveConfig
    {
        public int FileCount { get; set; }
        public FilenameType FilenameType { get; set; }
        public double TotalSizeValue { get; set; }
        public SizeUnit TotalSizeUnit { get; set; }
        public ContentType ContentType { get; set; }
        public string DriveLetter { get; set; }
        public string VolumeLabel { get; set; }
        public int Seed { get; set; }

        public DriveConfig()
        {
            FileCount = 20;
            FilenameType = FilenameType.FakePrivateDocuments;
            TotalSizeValue = 20;
            TotalSizeUnit = SizeUnit.MB;
            ContentType = ContentType.MixOfBoth;
            DriveLetter = "S:";
            VolumeLabel = "PRIVATESS";
            Seed = Environment.TickCount;
        }

        public ulong TotalSizeBytes
        {
            get
            {
                double multiplier;
                switch (TotalSizeUnit)
                {
                    case SizeUnit.MB:
                        multiplier = 1024.0 * 1024.0;
                        break;
                    case SizeUnit.GB:
                        multiplier = 1024.0 * 1024.0 * 1024.0;
                        break;
                    case SizeUnit.TB:
                        multiplier = 1024.0 * 1024.0 * 1024.0 * 1024.0;
                        break;
                    default:
                        multiplier = 1024.0 * 1024.0;
                        break;
                }

                double raw = TotalSizeValue * multiplier;
                if (raw < 1.0) return 1UL;
                if (raw > (double)ulong.MaxValue) return ulong.MaxValue;
                return (ulong)Math.Round(raw);
            }
        }
    }

    public sealed class VirtualFileEntry
    {
        public string Name { get; set; }
        public ulong Size { get; set; }
        public ulong IndexNumber { get; set; }
        public ulong Seed { get; set; }
        public ulong CreationTime { get; set; }
        public ulong LastWriteTime { get; set; }
        public ulong LastAccessTime { get; set; }
        public FileContentMode ContentMode { get; set; }
        public int PissTakeVariant { get; set; }
    }

    public static class ByteFormatter
    {
        private static readonly string[] Units = { "B", "KB", "MB", "GB", "TB", "PB" };

        public static string Format(ulong bytes)
        {
            double val = bytes;
            int idx = 0;
            while (val >= 1024.0 && idx < Units.Length - 1)
            {
                val /= 1024.0;
                idx++;
            }
            if (idx == 0)
            {
                return string.Format("{0} {1}", bytes, Units[idx]);
            }
            return string.Format("{0:0.##} {1}", val, Units[idx]);
        }
    }
}
