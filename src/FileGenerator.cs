using System;
using System.Collections.Generic;
using System.Text;

namespace SuperSecretedDrive
{
    public static class FileGenerator
    {
        private static readonly string[] RandomExtensions =
        {
            ".bin", ".dat", ".enc", ".raw", ".pak", ".img", ".blob",
            ".arc", ".tmp", ".vault", ".bak", ".dmp", ".seg", ".chunk"
        };

        private static readonly string[] FakePrivateBaseNames =
        {
            "Crypto_Wallet_Seed_Phrases",
            "Passwords_Master_Backup",
            "Offshore_Account_Cayman_Details",
            "Tax_Returns_Unfiled_Draft",
            "Private_Keys_RSA4096",
            "Browser_History_Full_Export",
            "Swiss_Bank_IBAN_Codes",
            "Secret_Project_Blueprints",
            "Executive_Bonus_Ledger",
            "Divorce_Lawyer_Notes_Confidential",
            "Bitcoin_Cold_Storage_Recovery",
            "VPN_Logs_Uncensored_Archive",
            "Personal_Medical_Records",
            "Passport_And_ID_Scans_HighRes",
            "Home_Safe_Combination_Notes",
            "Unpublished_Tell_All_Memoir",
            "Off_The_Books_Accounting",
            "Board_Meeting_Secret_Recordings",
            "Confidential_HR_Complaints",
            "NDA_Breach_Evidence_Bundle",
            "Secret_Recipes_Grandma_Vault",
            "Encrypted_Chat_Logs_Backup",
            "SSH_Root_Keys_Production",
            "Credit_Card_PIN_Backup",
            "Wire_Transfer_Receipts_Panama",
            "Internal_Audit_Whistleblower",
            "Biometric_Backup_Data",
            "Secret_Admirer_Letters",
            "Classified_Briefing_Deck",
            "Master_Recovery_Codes_2FA",
            "Private_Photo_Vault_Archive",
            "Estate_Will_Final_Revision",
            "Client_List_Do_Not_Share",
            "Source_Code_Secret_Algo",
            "Bank_Statement_Hidden_Account",
            "Insurance_Claim_Photos",
            "Salary_Negotiation_Leverage",
            "Emergency_Identity_Docs",
            "Restricted_Access_Credentials",
            "Top_Secret_Memo_Eyes_Only"
        };

        private static readonly string[] FakePrivateExtensions =
        {
            ".txt", ".pdf", ".docx", ".xlsx", ".csv", ".zip", ".json",
            ".pem", ".kdbx", ".jpg", ".png", ".tar.gz", ".7z", ".eml"
        };

        private static readonly string[] FakePrivateSuffixes =
        {
            "_FINAL", "_v2", "_v3", "_BACKUP", "_CONFIDENTIAL", "_DO_NOT_OPEN",
            "_2023", "_2024", "_2025", "_2026", "_Copy", "_Encrypted", "_Signed", "_NEW"
        };

        public static VirtualFileEntry[] GenerateFiles(DriveConfig config)
        {
            if (config == null) throw new ArgumentNullException("config");
            int count = Math.Max(1, config.FileCount);
            ulong totalBytes = Math.Max((ulong)count, config.TotalSizeBytes);

            Random rng = new Random(config.Seed);
            ulong[] sizes = DistributeSizes(count, totalBytes, rng);
            string[] names = GenerateUniqueNames(count, config.FilenameType, rng);

            VirtualFileEntry[] files = new VirtualFileEntry[count];
            long nowFileTime = DateTime.UtcNow.ToFileTimeUtc();
            const long ticksPerDay = 864000000000L;

            for (int i = 0; i < count; i++)
            {
                ulong seed = MixSeed((ulong)config.Seed, (ulong)(i + 1));
                int daysAgo = rng.Next(1, 900);
                long created = nowFileTime - (daysAgo * ticksPerDay) - (long)(rng.Next(0, 86400) * 10000000L);
                long modified = created + (long)(rng.Next(0, Math.Max(1, daysAgo / 2)) * ticksPerDay);
                if (modified > nowFileTime) modified = nowFileTime;

                FileContentMode mode = ResolveContentMode(config.ContentType, rng);

                files[i] = new VirtualFileEntry
                {
                    Name = names[i],
                    Size = sizes[i],
                    IndexNumber = (ulong)(i + 2), // 1 is reserved for root directory
                    Seed = seed,
                    CreationTime = (ulong)created,
                    LastWriteTime = (ulong)modified,
                    LastAccessTime = (ulong)nowFileTime,
                    ContentMode = mode,
                    PissTakeVariant = rng.Next(0, ContentGenerator.PissTakeVariantCount)
                };
            }

            // Sort case-insensitively so WinFsp ReadDirectory Marker works deterministically
            Array.Sort(files, delegate(VirtualFileEntry a, VirtualFileEntry b)
            {
                return StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name);
            });

            return files;
        }

        private static FileContentMode ResolveContentMode(ContentType contentType, Random rng)
        {
            switch (contentType)
            {
                case ContentType.TotallyRandom:
                    return FileContentMode.TotallyRandom;
                case ContentType.PissTake:
                    return FileContentMode.PissTake;
                case ContentType.MixOfBoth:
                    int pick = rng.Next(0, 3);
                    if (pick == 0) return FileContentMode.TotallyRandom;
                    if (pick == 1) return FileContentMode.PissTake;
                    return FileContentMode.HeaderThenRandom;
                default:
                    return FileContentMode.TotallyRandom;
            }
        }

        /// <summary>
        /// Distributes totalBytes across count files with realistic varied sizes (log-normal-like spread)
        /// such that the sum of all file sizes equals totalBytes exactly.
        /// </summary>
        public static ulong[] DistributeSizes(int count, ulong totalBytes, Random rng)
        {
            ulong[] result = new ulong[count];
            if (count == 1)
            {
                result[0] = totalBytes;
                return result;
            }

            // Generate varied weights using exp(normal) so we get a realistic mix of small, medium, and large files
            double[] weights = new double[count];
            double weightSum = 0.0;
            for (int i = 0; i < count; i++)
            {
                // Box-Muller transform for standard normal
                double u1 = 1.0 - rng.NextDouble();
                double u2 = 1.0 - rng.NextDouble();
                double z = Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Sin(2.0 * Math.PI * u2);
                // Clamp z to avoid extreme outliers eating 99.99% of the volume
                if (z < -2.2) z = -2.2;
                if (z > 2.2) z = 2.2;
                double w = Math.Exp(z * 1.15);
                weights[i] = w;
                weightSum += w;
            }

            // Reserve at least 1 byte per file, distribute the rest proportionally
            ulong remaining = totalBytes - (ulong)count;
            ulong allocated = 0;

            for (int i = 0; i < count; i++)
            {
                ulong share = (ulong)Math.Floor((weights[i] / weightSum) * (double)remaining);
                result[i] = 1UL + share;
                allocated += share;
            }

            // Fix any rounding remainder by adding/subtracting on the largest file(s)
            if (allocated < remaining)
            {
                ulong diff = remaining - allocated;
                int largestIdx = 0;
                for (int i = 1; i < count; i++)
                {
                    if (result[i] > result[largestIdx]) largestIdx = i;
                }
                result[largestIdx] += diff;
            }
            else if (allocated > remaining)
            {
                ulong diff = allocated - remaining;
                for (int i = 0; i < count && diff > 0; i++)
                {
                    ulong reducible = result[i] > 1UL ? result[i] - 1UL : 0UL;
                    ulong take = reducible < diff ? reducible : diff;
                    result[i] -= take;
                    diff -= take;
                }
            }

            return result;
        }

        private static string[] GenerateUniqueNames(int count, FilenameType filenameType, Random rng)
        {
            string[] names = new string[count];
            HashSet<string> used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < count; i++)
            {
                bool usePrivate;
                switch (filenameType)
                {
                    case FilenameType.Random:
                        usePrivate = false;
                        break;
                    case FilenameType.FakePrivateDocuments:
                        usePrivate = true;
                        break;
                    case FilenameType.MixOfBoth:
                        usePrivate = (rng.Next(0, 2) == 0);
                        break;
                    default:
                        usePrivate = false;
                        break;
                }

                string candidate = null;
                for (int attempt = 0; attempt < 32; attempt++)
                {
                    candidate = usePrivate
                        ? GenerateFakePrivateName(rng, attempt)
                        : GenerateRandomName(rng);

                    if (!used.Contains(candidate))
                    {
                        break;
                    }
                }

                if (used.Contains(candidate))
                {
                    int dot = candidate.LastIndexOf('.');
                    if (dot > 0)
                    {
                        candidate = candidate.Substring(0, dot) + "_" + (i + 1) + candidate.Substring(dot);
                    }
                    else
                    {
                        candidate = candidate + "_" + (i + 1);
                    }
                }

                used.Add(candidate);
                names[i] = candidate;
            }

            return names;
        }

        private static string GenerateFakePrivateName(Random rng, int attempt)
        {
            string baseName = FakePrivateBaseNames[rng.Next(FakePrivateBaseNames.Length)];
            string ext = FakePrivateExtensions[rng.Next(FakePrivateExtensions.Length)];

            if (attempt == 0 && rng.Next(0, 3) == 0)
            {
                return baseName + ext;
            }

            string suffix = FakePrivateSuffixes[rng.Next(FakePrivateSuffixes.Length)];
            if (attempt >= 2)
            {
                return string.Format("{0}{1}_{2:D3}{3}", baseName, suffix, rng.Next(1, 999), ext);
            }
            return baseName + suffix + ext;
        }

        private static string GenerateRandomName(Random rng)
        {
            const string chars = "abcdefghijklmnopqrstuvwxyz0123456789";
            int style = rng.Next(0, 3);
            string ext = RandomExtensions[rng.Next(RandomExtensions.Length)];

            if (style == 0)
            {
                // Hex/hash style
                StringBuilder sb = new StringBuilder(16);
                for (int i = 0; i < 16; i++)
                {
                    sb.Append("0123456789abcdef"[rng.Next(16)]);
                }
                return sb.ToString() + ext;
            }
            else if (style == 1)
            {
                // Prefix + alphanumeric
                string[] prefixes = { "data_", "file_", "obj_", "seg_", "blk_", "cache_", "dump_", "store_" };
                StringBuilder sb = new StringBuilder();
                sb.Append(prefixes[rng.Next(prefixes.Length)]);
                int len = rng.Next(6, 12);
                for (int i = 0; i < len; i++)
                {
                    sb.Append(chars[rng.Next(chars.Length)]);
                }
                return sb.ToString() + ext;
            }
            else
            {
                // Pure random string
                int len = rng.Next(8, 18);
                StringBuilder sb = new StringBuilder(len);
                for (int i = 0; i < len; i++)
                {
                    sb.Append(chars[rng.Next(chars.Length)]);
                }
                return sb.ToString() + ext;
            }
        }

        private static ulong MixSeed(ulong a, ulong b)
        {
            ulong z = a ^ (b * 0x9E3779B97F4A7C15UL);
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }
    }
}
