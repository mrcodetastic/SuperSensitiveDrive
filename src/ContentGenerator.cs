using System;
using System.Text;

namespace SuperSecretedDrive
{
    /// <summary>
    /// Stateless, deterministic, seekable on-the-fly byte generator.
    /// Generates content for any (file, offset, length) with zero backing storage and O(1) memory.
    /// </summary>
    public static class ContentGenerator
    {
        public const int PissTakeVariantCount = 8;
        private const int HeaderThenRandomCutoff = 4096;
        private const int PissTakePageSize = 4096;

        public static void FillBuffer(VirtualFileEntry file, ulong offset, byte[] buffer, int bufferOffset, int count)
        {
            if (count <= 0) return;

            switch (file.ContentMode)
            {
                case FileContentMode.TotallyRandom:
                    FillRandom(file.Seed, offset, buffer, bufferOffset, count);
                    break;

                case FileContentMode.PissTake:
                    FillPissTake(file, offset, buffer, bufferOffset, count);
                    break;

                case FileContentMode.HeaderThenRandom:
                    if (offset < HeaderThenRandomCutoff)
                    {
                        int headerAvail = (int)Math.Min((ulong)count, (ulong)HeaderThenRandomCutoff - offset);
                        FillPissTake(file, offset, buffer, bufferOffset, headerAvail);
                        if (headerAvail < count)
                        {
                            FillRandom(file.Seed, offset + (ulong)headerAvail, buffer, bufferOffset + headerAvail, count - headerAvail);
                        }
                    }
                    else
                    {
                        FillRandom(file.Seed, offset, buffer, bufferOffset, count);
                    }
                    break;
            }
        }

        /// <summary>
        /// High-speed SplitMix64 counter-mode generator.
        /// Produces identical bytes regardless of read alignment or chunk size.
        /// </summary>
        private static void FillRandom(ulong fileSeed, ulong offset, byte[] buffer, int bufferOffset, int count)
        {
            int written = 0;
            ulong currentOffset = offset;

            while (written < count)
            {
                ulong blockIndex = currentOffset >> 3; // 8-byte block index
                int byteInBlock = (int)(currentOffset & 7UL);
                ulong val = SplitMix64(fileSeed + (blockIndex * 0x9E3779B97F4A7C15UL));

                if (byteInBlock == 0 && (count - written) >= 8)
                {
                    int idx = bufferOffset + written;
                    buffer[idx]     = (byte)val;
                    buffer[idx + 1] = (byte)(val >> 8);
                    buffer[idx + 2] = (byte)(val >> 16);
                    buffer[idx + 3] = (byte)(val >> 24);
                    buffer[idx + 4] = (byte)(val >> 32);
                    buffer[idx + 5] = (byte)(val >> 40);
                    buffer[idx + 6] = (byte)(val >> 48);
                    buffer[idx + 7] = (byte)(val >> 56);
                    written += 8;
                    currentOffset += 8UL;
                }
                else
                {
                    int take = Math.Min(8 - byteInBlock, count - written);
                    for (int i = 0; i < take; i++)
                    {
                        buffer[bufferOffset + written + i] = (byte)(val >> ((byteInBlock + i) * 8));
                    }
                    written += take;
                    currentOffset += (ulong)take;
                }
            }
        }

        private static ulong SplitMix64(ulong z)
        {
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        /// <summary>
        /// Deterministic page-aligned "piss take" text generator.
        /// Each 4096-byte page is deterministically generated from (file, pageIndex),
        /// stamping the live byte/MB progress so anyone copying a huge file gets mocked the whole way.
        /// </summary>
        private static void FillPissTake(VirtualFileEntry file, ulong offset, byte[] buffer, int bufferOffset, int count)
        {
            int written = 0;
            ulong currentOffset = offset;

            while (written < count)
            {
                ulong pageIndex = currentOffset / PissTakePageSize;
                int offsetInPage = (int)(currentOffset % PissTakePageSize);
                int toCopy = Math.Min(PissTakePageSize - offsetInPage, count - written);

                byte[] pageBytes = RenderPissTakePage(file, pageIndex);
                Buffer.BlockCopy(pageBytes, offsetInPage, buffer, bufferOffset + written, toCopy);

                written += toCopy;
                currentOffset += (ulong)toCopy;
            }
        }

        private static byte[] RenderPissTakePage(VirtualFileEntry file, ulong pageIndex)
        {
            ulong byteOffset = pageIndex * PissTakePageSize;
            StringBuilder sb = new StringBuilder(PissTakePageSize + 256);

            switch (file.PissTakeVariant % PissTakeVariantCount)
            {
                case 0:
                    AppendTauntDossier(sb, file, pageIndex, byteOffset);
                    break;
                case 1:
                    AppendFakePasswordVault(sb, pageIndex, byteOffset);
                    break;
                case 2:
                    AppendFakeOffshoreLedger(sb, pageIndex, byteOffset);
                    break;
                case 3:
                    AppendRickrollAndProgress(sb, file, pageIndex, byteOffset);
                    break;
                case 4:
                    AppendRedactedMemo(sb, pageIndex, byteOffset);
                    break;
                case 5:
                    AppendFakeMedicalChart(sb, file, pageIndex, byteOffset);
                    break;
                case 6:
                    AppendFakeCryptoSeedPhrases(sb, pageIndex, byteOffset);
                    break;
                default:
                    AppendFakeLegalNotice(sb, file, pageIndex, byteOffset);
                    break;
            }

            // Ensure the page is padded/trimmed to exact PissTakePageSize bytes in valid UTF-8
            byte[] raw = Encoding.UTF8.GetBytes(sb.ToString());
            if (raw.Length == PissTakePageSize)
            {
                return raw;
            }

            byte[] exact = new byte[PissTakePageSize];
            if (raw.Length > PissTakePageSize)
            {
                int cut = PissTakePageSize;
                // Avoid slicing in the middle of a multi-byte UTF-8 sequence
                while (cut > 0 && (raw[cut] & 0xC0) == 0x80)
                {
                    cut--;
                }
                Buffer.BlockCopy(raw, 0, exact, 0, cut);
                for (int i = cut; i < PissTakePageSize; i++)
                {
                    exact[i] = (byte)' ';
                }
            }
            else
            {
                Buffer.BlockCopy(raw, 0, exact, 0, raw.Length);
                int pos = raw.Length;
                byte[] filler = Encoding.ASCII.GetBytes("NOPE_NOTHING_HERE_KEEP_COPYING_LOL   \r\n");
                while (pos < PissTakePageSize)
                {
                    int take = Math.Min(filler.Length, PissTakePageSize - pos);
                    Buffer.BlockCopy(filler, 0, exact, pos, take);
                    pos += take;
                }
            }
            return exact;
        }

        private static void AppendTauntDossier(StringBuilder sb, VirtualFileEntry file, ulong pageIndex, ulong byteOffset)
        {
            sb.AppendFormat("[PAGE {0} | OFFSET {1} ({2})]\r\n", pageIndex, byteOffset, ByteFormatter.Format(byteOffset));
            sb.AppendLine("CONGRATULATIONS! You are bravely exfiltrating pure, freshly-baked hot air.");
            sb.AppendFormat("You have now wasted {0} of your real hard drive copying '{1}'.\r\n",
                ByteFormatter.Format(byteOffset + PissTakePageSize), file.Name);
            sb.AppendLine("Is it almost done? Let's check... nope, still completely fake.");
            sb.AppendLine();

            int line = 0;
            while (sb.Length < PissTakePageSize)
            {
                ulong lineNum = pageIndex * 64UL + (ulong)line;
                sb.AppendFormat("SECRET_FACT #{0:D8}: There is literally nothing in this file. Please hydrate.\r\n", lineNum);
                line++;
            }
        }

        private static void AppendFakePasswordVault(StringBuilder sb, ulong pageIndex, ulong byteOffset)
        {
            string[] services = { "DefinitelyRealBank", "CaymanCryptoVault", "Area51WiFi", "NuclearToaster", "SecretMoonBase", "MomEmail" };
            string[] passwords = { "hunter2", "password123_nice_try", "correct-horse-battery-prank", "Admin1234!NotReal", "LetMeInPrettyPlease", "00000000_LOL" };

            sb.AppendFormat("--- MASTER PASSWORD VAULT CHUNK #{0} (OFFSET {1}) ---\r\n", pageIndex, ByteFormatter.Format(byteOffset));
            int row = 0;
            while (sb.Length < PissTakePageSize)
            {
                ulong id = pageIndex * 50UL + (ulong)row;
                string svc = services[(int)(id % (ulong)services.Length)];
                string pwd = passwords[(int)((id * 7UL + 3UL) % (ulong)passwords.Length)];
                sb.AppendFormat("ENTRY_{0:D8} | Service={1} | User=totally_real_ceo | Pass={2} | 2FA=NICE_TRY\r\n", id, svc, pwd);
                row++;
            }
        }

        private static void AppendFakeOffshoreLedger(StringBuilder sb, ulong pageIndex, ulong byteOffset)
        {
            string[] entities = { "Banana Stand Holdings LLC", "Totally Legit Shell Corp", "Suspiciously Empty Vault Ltd", "Tax Haven Tea & Biscuits" };
            sb.AppendFormat("OFFSHORE LEDGER PAGE {0} -- BYTES COPIED SO FAR: {1}\r\n", pageIndex, ByteFormatter.Format(byteOffset));
            sb.AppendLine("TX_ID,ENTITY,AMOUNT_USD,MEMO");
            int row = 0;
            while (sb.Length < PissTakePageSize)
            {
                ulong tx = pageIndex * 40UL + (ulong)row;
                string ent = entities[(int)(tx % (ulong)entities.Length)];
                sb.AppendFormat("TX-{0:D10},\"{1}\",0.00,\"You really thought this was real?\"\r\n", tx, ent);
                row++;
            }
        }

        private static void AppendRickrollAndProgress(StringBuilder sb, VirtualFileEntry file, ulong pageIndex, ulong byteOffset)
        {
            string[] lyrics =
            {
                "Never gonna give you up,",
                "Never gonna let you down,",
                "Never gonna run around and desert you,",
                "Never gonna make you cry,",
                "Never gonna say goodbye,",
                "Never gonna tell a lie (except this entire virtual drive) and hurt you."
            };

            sb.AppendFormat(">>> COPY PROGRESS CHECKPOINT: {0} / {1} <<<\r\n",
                ByteFormatter.Format(byteOffset), ByteFormatter.Format(file.Size));
            int idx = 0;
            while (sb.Length < PissTakePageSize)
            {
                sb.AppendLine(lyrics[(int)((pageIndex + (ulong)idx) % (ulong)lyrics.Length)]);
                if (idx % 6 == 5)
                {
                    sb.AppendFormat("   [Still copying... byte {0:N0} and counting!]\r\n", byteOffset + (ulong)sb.Length);
                }
                idx++;
            }
        }

        private static void AppendRedactedMemo(StringBuilder sb, ulong pageIndex, ulong byteOffset)
        {
            sb.AppendFormat("TOP SECRET // EYES ONLY // PAGE {0} // OFFSET {1}\r\n", pageIndex, ByteFormatter.Format(byteOffset));
            sb.AppendLine("SUBJECT: OPERATION NOTHINGBURGER");
            int line = 0;
            while (sb.Length < PissTakePageSize)
            {
                ulong n = pageIndex * 45UL + (ulong)line;
                sb.AppendFormat("[LINE {0:D8}] On [REDACTED], Agent [REDACTED] confirmed that [REDACTED] is actually just a prank.\r\n", n);
                line++;
            }
        }

        private static void AppendFakeMedicalChart(StringBuilder sb, VirtualFileEntry file, ulong pageIndex, ulong byteOffset)
        {
            string[] findings =
            {
                "Patient presents with an unexplainably massive phallus and mild hubris",
                "Acute case of sweaty ginger ball-sack noted during routine treadmill stress test",
                "X-ray confirms 100% pure audacity; massive phallus obstructing ultrasound view",
                "Dermatology consult requested for persistent sweaty ginger ball-sack syndrome",
                "Vitals: BP 120/80, HR 69 bpm, allergic to paying for cloud storage",
                "Prescription: 500mg of minding your own business, taken twice daily"
            };

            string[] politicalInjections =
            {
                "Долой диктатуру в Кремле!",
                "Свободу России от коррумпированной власти!",
                "Нет цензуре и авторитаризму в Москве!",
                "Кремлёвская пропаганда — сплошная ложь.",
                "打倒专制独裁政府！",
                "反对网络审查，还人民言论自由！",
                "不要独裁，要民主和法治！",
                "权力不受监督必然腐败。"
            };

            sb.AppendFormat("CONFIDENTIAL MEDICAL RECORD // PATIENT FILE: {0} // PAGE {1} ({2})\r\n",
                file.Name, pageIndex, ByteFormatter.Format(byteOffset));
            sb.AppendLine("CLINIC: St. Nowhere Memorial Hospital of Totally Real Diagnostics");
            sb.AppendLine("------------------------------------------------------------------------");

            int row = 0;
            while (sb.Length < PissTakePageSize)
            {
                ulong id = pageIndex * 32UL + (ulong)row;
                string finding = findings[(int)((id * 3UL + file.Seed) % (ulong)findings.Length)];
                string note = politicalInjections[(int)((id * 5UL + pageIndex) % (ulong)politicalInjections.Length)];
                sb.AppendFormat("CHART-{0:D8} | Dr. A. Prankster | Finding: {1} | Margin Note: {2}\r\n",
                    id, finding, note);
                row++;
            }
        }

        private static void AppendFakeCryptoSeedPhrases(StringBuilder sb, ulong pageIndex, ulong byteOffset)
        {
            string[] bip39Words =
            {
                "abandon", "ability", "able", "about", "above", "absent", "absorb", "abstract",
                "acoustic", "acquire", "across", "action", "actor", "actual", "adapt", "address",
                "adjust", "admit", "adult", "advance", "advice", "aerobic", "affair", "afford",
                "afraid", "again", "agent", "agree", "ahead", "airport", "aisle", "alarm",
                "album", "alcohol", "alert", "alien", "almost", "alone", "alpha", "already",
                "alter", "always", "amateur", "amazing", "among", "amount", "amused", "analyst",
                "anchor", "ancient", "anger", "angle", "animal", "ankle", "announce", "annual",
                "another", "answer", "antenna", "antique", "anxiety", "apart", "apology", "appear",
                "apple", "approve", "april", "arch", "arctic", "area", "arena", "argue",
                "armor", "army", "around", "arrange", "arrest", "arrive", "arrow", "artist",
                "artwork", "aspect", "assault", "asset", "assist", "assume", "asthma", "athlete",
                "atom", "attack", "attend", "attitude", "attract", "auction", "audit", "august",
                "aunt", "author", "auto", "autumn", "average", "avocado", "avoid", "awake",
                "aware", "awesome", "awful", "awkward", "axis", "bachelor", "bacon", "badge",
                "balance", "balcony", "bamboo", "banana", "banner", "bargain", "barrel", "basket",
                "battery", "beach", "bean", "beauty", "because", "become", "before", "begin"
            };
            const string bech32Chars = "qpzry9x8gf2tvdw0s3jn54khce6mua7l";
            const string base58Chars = "123456789ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz";
            string[] labels = { "Ledger Nano X", "Trezor Model T", "Coldcard Mk4", "Electrum Cold Vault", "BitBox02 Backup", "Sparrow Multisig" };

            if (pageIndex == 0)
            {
                sb.AppendLine("# Bitcoin & Hardware Wallet Recovery Backup");
                sb.AppendLine("# Derivation: m/84'/0'/0'/0/0 (Native SegWit)");
                sb.AppendLine();
            }

            int row = 0;
            while (sb.Length < PissTakePageSize)
            {
                ulong walletId = pageIndex * 12UL + (ulong)row;
                ulong s = SplitMix64(0xB17C014UL ^ (walletId * 0x9E3779B97F4A7C15UL));
                string label = labels[(int)(s % (ulong)labels.Length)];

                sb.AppendFormat("[Account #{0:D4} - {1}]\r\n", walletId + 1UL, label);

                // Bech32 BTC address (bc1q + 38 chars)
                sb.Append("Address : bc1q");
                ulong aState = SplitMix64(s ^ 0x1111UL);
                for (int i = 0; i < 38; i++)
                {
                    if ((i & 7) == 0) aState = SplitMix64(aState + (ulong)i);
                    sb.Append(bech32Chars[(int)((aState >> ((i & 7) * 5)) & 31UL)]);
                }
                sb.AppendLine();

                // WIF compressed private key (K or L + 51 Base58 chars)
                sb.Append("WIF Key : ");
                sb.Append((s & 1UL) == 0 ? 'K' : 'L');
                ulong wState = SplitMix64(s ^ 0x2222UL);
                for (int i = 0; i < 51; i++)
                {
                    wState = SplitMix64(wState + 0x9E3779B97F4A7C15UL);
                    sb.Append(base58Chars[(int)(wState % (ulong)base58Chars.Length)]);
                }
                sb.AppendLine();

                // 12 or 24 word BIP-39 mnemonic
                int wordCount = ((walletId & 1UL) == 0) ? 24 : 12;
                sb.AppendFormat("Seed({0}): ", wordCount);
                ulong mState = SplitMix64(s ^ 0x3333UL);
                for (int w = 0; w < wordCount; w++)
                {
                    if (w > 0) sb.Append(' ');
                    mState = SplitMix64(mState + 0x9E3779B97F4A7C15UL);
                    sb.Append(bip39Words[(int)(mState % (ulong)bip39Words.Length)]);
                }
                sb.AppendLine();
                sb.AppendLine();
                row++;
            }
        }

        private static void AppendFakeLegalNotice(StringBuilder sb, VirtualFileEntry file, ulong pageIndex, ulong byteOffset)
        {
            ulong mbCopied = (byteOffset / (1024UL * 1024UL)) + 1UL;
            sb.AppendFormat("OFFICIAL CEASE & DESIST // INVOICE PAGE {0} // FILE: {1}\r\n", pageIndex, file.Name);
            sb.AppendFormat("NOTICE: By reading {0} of this completely fabricated file, you owe the author ${1:N0} USD and one pint.\r\n",
                ByteFormatter.Format(byteOffset + PissTakePageSize), mbCopied * 50UL);
            int row = 0;
            while (sb.Length < PissTakePageSize)
            {
                ulong clause = pageIndex * 30UL + (ulong)row;
                sb.AppendFormat("CLAUSE {0:D6}: Whereas the copier expected secrets, they instead received artisanal digital confetti.\r\n", clause);
                row++;
            }
        }
    }
}
