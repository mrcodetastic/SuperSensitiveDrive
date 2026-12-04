<p align="center">
  <img src="assets/logo.png" alt="Super Sensitive Drive Logo" width="160" />
</p>

<h1 align="center">Super Sensitive Drive (SSD)</h1>

<p align="center">
  <em>Terabytes of classified nothing, freshly baked on the fly.</em>
</p>

---

## Why Does This Exist?

Let's be honest: **AI may have broken encryption, exposing your cloud storage, your backups, and your deepest digital secrets — but that doesn't mean anything accessible is actually of value.**

Everyone is panicking about post-quantum cryptography, zero-trust vaults, and AI-powered password cracking. Meanwhile, we're taking the ancient, time-honored countermeasure of **strategic nonsense**. If some nosy snooper, overzealous scraper, or rogue AI agent breaks into your storage expecting a goldmine of private keys and offshore bank accounts, why let them walk away empty-handed when they can walk away with **4 terabytes of freshly synthesized hot air**?

And look: if you've got piles of space (or someone else's bandwidth, backup quota, or hard drive is about to be tested to its absolute limits), **you might as well fill it up**. With **Super Sensitive Drive**, you can conjure up a gleaming, read-only virtual drive labeled **`PRIVATESS`** stuffed to the brim with tempting fake documents—taking up **literally 0 bytes on your real disk** and **virtually zero RAM**—until someone actually tries to copy them off. At that exact moment, SSD dutifully generates gigabytes or terabytes of pure random entropy or weaponized prank text on the fly at ~2 GB/s.

---

## Screenshots

### Main Utility Window
![Super Sensitive Drive GUI](assets/screenshot-app.png)

### Mounted as `PRIVATESS (S:)` Drive in Windows Explorer
![Mounted PRIVATESS Drive in Explorer](assets/screenshot-explorer.jpg)

---

## How It Works (Without Melting Your PC)

- **0 bytes on disk**: None of the files actually exist. They are pure virtual illusions served through **WinFsp**.
- **O(1) RAM for file contents**: Whether you configure 20 MB or 50 TB, SSD never stores file contents in memory. Every byte at `(file, offset)` is computed mathematically on the fly as it is read (using a fast seekable counter-mode generator), so even copying a 10 TB file uses ~64 KB of scratch buffer—while still returning consistent bytes if Windows seeks or re-reads.
- **Strictly Read-Only**: Mounted with WinFsp `ReadOnlyVolume` and `FILE_ATTRIBUTE_READONLY` on every entry. Look, copy, waste your own disk space—just don't touch.

---

## Features

- **Single-window native Windows GUI** (64-bit WinForms)
- **Number of files**: 1 to 100,000 virtual files with realistic, varied file sizes
- **Filename types**:
  - `Fake Private Documents` (e.g. `Crypto_Wallet_Seed_Phrases_FINAL.txt`, `Offshore_Account_Cayman_Details_2025.pdf`, `Passwords_Master_Backup.kdbx`)
  - `Random` (hex/hash/binary-looking filenames)
  - `Mix of Both`
- **Total size (all files)**: numeric input + `MB` / `GB` / `TB` unit selector (file sizes are distributed realistically and sum to your exact target)
- **Contents type**:
  - `Totally Random`: high-entropy incompressible random data (~2 GB/s)
  - `Piss Take`: deterministic prank dossiers, fake password vaults, Cayman Islands Banana Stand ledgers, Rickroll checkpoints, and live copy-progress taunts stamped with how many MB/GB the copier has wasted so far
  - `Mix of Both`: a blend of prank files, pure random files, and prank-header + random-body files
- **Drive letter selector**: automatically lists free drive letters (mounts with volume label `PRIVATESS`)
- **Live telemetry**: watch the "Generated on the fly" byte counter tick up in real time as files are read or copied

---

## Dependencies

- **Windows 10 / 11 (64-bit)**
- **[WinFsp](https://winfsp.dev/)** (Windows File System Proxy) — only the **Core** runtime is required. `SSD.exe` automatically locates `winfsp-x64.dll` via the Windows Registry or standard install path.

---

## Building

Run the included PowerShell build script (uses `.NET 8 SDK` if installed, or automatically falls back to Windows' built-in .NET Framework 4.x `csc.exe`—no extra SDK required):

```powershell
.\build.ps1
```

To build and run the automated verification test suite:

```powershell
.\build.ps1 -RunTests
```

The compiled executable is written to `bin\SSD.exe` with the application icon embedded.

You can also open `SSD.csproj` in Visual Studio or run `dotnet build` if you have the .NET 8 SDK installed.
