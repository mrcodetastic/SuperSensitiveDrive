using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace SuperSecretedDrive
{
    internal static class WinFspNative
    {
        // NTSTATUS codes
        public const uint STATUS_SUCCESS = 0x00000000u;
        public const uint STATUS_END_OF_FILE = 0xC0000011u;
        public const uint STATUS_OBJECT_NAME_NOT_FOUND = 0xC0000034u;
        public const uint STATUS_OBJECT_PATH_NOT_FOUND = 0xC000003Au;
        public const uint STATUS_INVALID_PARAMETER = 0xC000000Du;
        public const uint STATUS_INVALID_DEVICE_REQUEST = 0xC0000010u;
        public const uint STATUS_NOT_A_DIRECTORY = 0xC0000103u;
        public const uint STATUS_FILE_IS_A_DIRECTORY = 0xC00000BAu;
        public const uint STATUS_MEDIA_WRITE_PROTECTED = 0xC00000A2u;
        public const uint STATUS_BUFFER_OVERFLOW = 0x80000005u;
        public const uint STATUS_ACCESS_DENIED = 0xC0000022u;

        // Win32 File Attributes
        public const uint FILE_ATTRIBUTE_READONLY = 0x00000001u;
        public const uint FILE_ATTRIBUTE_DIRECTORY = 0x00000010u;
        public const uint FILE_ATTRIBUTE_ARCHIVE = 0x00000020u;
        public const uint FILE_ATTRIBUTE_NORMAL = 0x00000080u;

        // CreateOptions flags
        public const uint FILE_DIRECTORY_FILE = 0x00000001u;
        public const uint FILE_NON_DIRECTORY_FILE = 0x00000040u;

        // WinFsp Device Name
        public const string FSP_FSCTL_DISK_DEVICE_NAME = "WinFsp.Disk";

        // FSP_FSCTL_VOLUME_PARAMS bitfield flags
        public const uint FLAG_CASE_SENSITIVE_SEARCH = 1u << 0;
        public const uint FLAG_CASE_PRESERVED_NAMES = 1u << 1;
        public const uint FLAG_UNICODE_ON_DISK = 1u << 2;
        public const uint FLAG_PERSISTENT_ACLS = 1u << 3;
        public const uint FLAG_READ_ONLY_VOLUME = 1u << 9;
        public const uint FLAG_POST_CLEANUP_WHEN_MODIFIED_ONLY = 1u << 10;
        public const uint FLAG_PASS_QUERY_DIRECTORY_FILENAME = 1u << 13;
        public const uint FLAG_UM_FILE_CONTEXT_IS_USER_CONTEXT2 = 1u << 16;

        // FSP_FILE_SYSTEM_INTERFACE slot indices (x64 function pointer table)
        public const int IFACE_SLOT_GET_VOLUME_INFO = 0;
        public const int IFACE_SLOT_SET_VOLUME_LABEL = 1;
        public const int IFACE_SLOT_GET_SECURITY_BY_NAME = 2;
        public const int IFACE_SLOT_CREATE = 3;
        public const int IFACE_SLOT_OPEN = 4;
        public const int IFACE_SLOT_OVERWRITE = 5;
        public const int IFACE_SLOT_CLEANUP = 6;
        public const int IFACE_SLOT_CLOSE = 7;
        public const int IFACE_SLOT_READ = 8;
        public const int IFACE_SLOT_WRITE = 9;
        public const int IFACE_SLOT_FLUSH = 10;
        public const int IFACE_SLOT_GET_FILE_INFO = 11;
        public const int IFACE_SLOT_SET_BASIC_INFO = 12;
        public const int IFACE_SLOT_SET_FILE_SIZE = 13;
        public const int IFACE_SLOT_CAN_DELETE = 14;
        public const int IFACE_SLOT_RENAME = 15;
        public const int IFACE_SLOT_GET_SECURITY = 16;
        public const int IFACE_SLOT_SET_SECURITY = 17;
        public const int IFACE_SLOT_READ_DIRECTORY = 18;
        public const int IFACE_SLOT_GET_DIR_INFO_BY_NAME = 24;
        public const int IFACE_TOTAL_SLOTS = 64;

        public const int DIR_INFO_HEADER_SIZE = 104; // offsetof(FSP_FSCTL_DIR_INFO, FileNameBuf)

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct FspVolumeParams
        {
            public ushort Version;
            public ushort SectorSize;
            public ushort SectorsPerAllocationUnit;
            public ushort MaxComponentLength;
            public ulong VolumeCreationTime;
            public uint VolumeSerialNumber;
            public uint TransactTimeout;
            public uint IrpTimeout;
            public uint IrpCapacity;
            public uint FileInfoTimeout;
            public uint Flags;

            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 192)]
            public char[] Prefix;

            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
            public char[] FileSystemName;

            // V1 extension fields (zeroed when Version == 0)
            public uint KmAdditionalFlags;
            public uint VolumeInfoTimeout;
            public uint DirInfoTimeout;
            public uint SecurityTimeout;
            public uint StreamInfoTimeout;
            public uint EaTimeout;
            public uint FsextControlCode;
            public uint Reserved32;
            public ulong Reserved64_0;
            public ulong Reserved64_1;

            public static FspVolumeParams CreateDefault()
            {
                FspVolumeParams p = new FspVolumeParams();
                p.Prefix = new char[192];
                p.FileSystemName = new char[16];
                return p;
            }

            public void SetFileSystemName(string name)
            {
                if (FileSystemName == null || FileSystemName.Length != 16)
                {
                    FileSystemName = new char[16];
                }
                Array.Clear(FileSystemName, 0, FileSystemName.Length);
                if (!string.IsNullOrEmpty(name))
                {
                    int len = Math.Min(name.Length, 15);
                    name.CopyTo(0, FileSystemName, 0, len);
                }
            }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct FspVolumeInfo
        {
            public ulong TotalSize;
            public ulong FreeSize;
            public ushort VolumeLabelLength;

            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
            public char[] VolumeLabel;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct FspFileInfo
        {
            public uint FileAttributes;
            public uint ReparseTag;
            public ulong AllocationSize;
            public ulong FileSize;
            public ulong CreationTime;
            public ulong LastAccessTime;
            public ulong LastWriteTime;
            public ulong ChangeTime;
            public ulong IndexNumber;
            public uint HardLinks;
            public uint EaSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct FspDirInfoHeader
        {
            public ushort Size;
            // 6 bytes implicit padding for 8-byte alignment of FspFileInfo
            public FspFileInfo FileInfo;
            public ulong NextOffset;
            public ulong Pad1;
            public ulong Pad2;
        }

        // WinFsp callback delegates
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        public delegate uint GetVolumeInfoDelegate(
            IntPtr fileSystem,
            IntPtr volumeInfoPtr);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        public delegate uint SetVolumeLabelDelegate(
            IntPtr fileSystem,
            [MarshalAs(UnmanagedType.LPWStr)] string volumeLabel,
            IntPtr volumeInfoPtr);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        public delegate uint GetSecurityByNameDelegate(
            IntPtr fileSystem,
            [MarshalAs(UnmanagedType.LPWStr)] string fileName,
            IntPtr pFileAttributes,
            IntPtr securityDescriptor,
            IntPtr pSecurityDescriptorSize);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        public delegate uint CreateDelegate(
            IntPtr fileSystem,
            [MarshalAs(UnmanagedType.LPWStr)] string fileName,
            uint createOptions,
            uint grantedAccess,
            uint fileAttributes,
            IntPtr securityDescriptor,
            ulong allocationSize,
            out IntPtr pFileContext,
            IntPtr fileInfoPtr);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        public delegate uint OpenDelegate(
            IntPtr fileSystem,
            [MarshalAs(UnmanagedType.LPWStr)] string fileName,
            uint createOptions,
            uint grantedAccess,
            out IntPtr pFileContext,
            IntPtr fileInfoPtr);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        public delegate uint OverwriteDelegate(
            IntPtr fileSystem,
            IntPtr fileContext,
            uint fileAttributes,
            [MarshalAs(UnmanagedType.I1)] bool replaceFileAttributes,
            ulong allocationSize,
            IntPtr fileInfoPtr);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        public delegate void CleanupDelegate(
            IntPtr fileSystem,
            IntPtr fileContext,
            [MarshalAs(UnmanagedType.LPWStr)] string fileName,
            uint flags);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        public delegate void CloseDelegate(
            IntPtr fileSystem,
            IntPtr fileContext);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        public delegate uint ReadDelegate(
            IntPtr fileSystem,
            IntPtr fileContext,
            IntPtr buffer,
            ulong offset,
            uint length,
            out uint bytesTransferred);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        public delegate uint WriteDelegate(
            IntPtr fileSystem,
            IntPtr fileContext,
            IntPtr buffer,
            ulong offset,
            uint length,
            [MarshalAs(UnmanagedType.I1)] bool writeToEndOfFile,
            [MarshalAs(UnmanagedType.I1)] bool constrainedIo,
            out uint bytesTransferred,
            IntPtr fileInfoPtr);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        public delegate uint FlushDelegate(
            IntPtr fileSystem,
            IntPtr fileContext,
            IntPtr fileInfoPtr);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        public delegate uint GetFileInfoDelegate(
            IntPtr fileSystem,
            IntPtr fileContext,
            IntPtr fileInfoPtr);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        public delegate uint SetBasicInfoDelegate(
            IntPtr fileSystem,
            IntPtr fileContext,
            uint fileAttributes,
            ulong creationTime,
            ulong lastAccessTime,
            ulong lastWriteTime,
            ulong changeTime,
            IntPtr fileInfoPtr);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        public delegate uint SetFileSizeDelegate(
            IntPtr fileSystem,
            IntPtr fileContext,
            ulong newSize,
            [MarshalAs(UnmanagedType.I1)] bool setAllocationSize,
            IntPtr fileInfoPtr);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        public delegate uint CanDeleteDelegate(
            IntPtr fileSystem,
            IntPtr fileContext,
            [MarshalAs(UnmanagedType.LPWStr)] string fileName);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        public delegate uint RenameDelegate(
            IntPtr fileSystem,
            IntPtr fileContext,
            [MarshalAs(UnmanagedType.LPWStr)] string fileName,
            [MarshalAs(UnmanagedType.LPWStr)] string newFileName,
            [MarshalAs(UnmanagedType.I1)] bool replaceIfExists);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        public delegate uint GetSecurityDelegate(
            IntPtr fileSystem,
            IntPtr fileContext,
            IntPtr securityDescriptor,
            IntPtr pSecurityDescriptorSize);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        public delegate uint SetSecurityDelegate(
            IntPtr fileSystem,
            IntPtr fileContext,
            uint securityInformation,
            IntPtr modificationDescriptor);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        public delegate uint ReadDirectoryDelegate(
            IntPtr fileSystem,
            IntPtr fileContext,
            [MarshalAs(UnmanagedType.LPWStr)] string pattern,
            [MarshalAs(UnmanagedType.LPWStr)] string marker,
            IntPtr buffer,
            uint bufferLength,
            out uint bytesTransferred);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        public delegate uint GetDirInfoByNameDelegate(
            IntPtr fileSystem,
            IntPtr fileContext,
            [MarshalAs(UnmanagedType.LPWStr)] string fileName,
            IntPtr dirInfoPtr);

        // Exported WinFsp DLL function delegates
        [UnmanagedFunctionPointer(CallingConvention.Winapi, CharSet = CharSet.Unicode)]
        public delegate uint FspFileSystemCreateDelegate(
            [MarshalAs(UnmanagedType.LPWStr)] string devicePath,
            ref FspVolumeParams volumeParams,
            IntPtr ifacePtr,
            out IntPtr pFileSystem);

        [UnmanagedFunctionPointer(CallingConvention.Winapi, CharSet = CharSet.Unicode)]
        public delegate uint FspFileSystemSetMountPointDelegate(
            IntPtr fileSystem,
            [MarshalAs(UnmanagedType.LPWStr)] string mountPoint);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        public delegate uint FspFileSystemStartDispatcherDelegate(
            IntPtr fileSystem,
            uint threadCount);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        public delegate void FspFileSystemStopDispatcherDelegate(
            IntPtr fileSystem);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        public delegate void FspFileSystemDeleteDelegate(
            IntPtr fileSystem);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        [return: MarshalAs(UnmanagedType.I1)]
        public delegate bool FspFileSystemAddDirInfoDelegate(
            IntPtr dirInfo,
            IntPtr buffer,
            uint length,
            ref uint bytesTransferred);

        // Loaded function pointers
        private static readonly object LoadLock = new object();
        private static IntPtr _dllHandle = IntPtr.Zero;

        public static FspFileSystemCreateDelegate FspFileSystemCreate;
        public static FspFileSystemSetMountPointDelegate FspFileSystemSetMountPoint;
        public static FspFileSystemStartDispatcherDelegate FspFileSystemStartDispatcher;
        public static FspFileSystemStopDispatcherDelegate FspFileSystemStopDispatcher;
        public static FspFileSystemDeleteDelegate FspFileSystemDelete;
        public static FspFileSystemAddDirInfoDelegate FspFileSystemAddDirInfo;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryW(string lpLibFileName);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
        private static extern IntPtr GetProcAddress(IntPtr hModule, string procName);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(
            string stringSecurityDescriptor,
            uint stringSDRevision,
            out IntPtr securityDescriptor,
            out uint securityDescriptorSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr LocalFree(IntPtr hMem);

        public static string FindWinFspDllPath()
        {
            string dllName = IntPtr.Size == 8 ? "winfsp-x64.dll" : "winfsp-x86.dll";

            // 1. Check registry (standard WinFsp installer location)
            string[] regKeys =
            {
                @"SOFTWARE\WOW6432Node\WinFsp",
                @"SOFTWARE\WinFsp"
            };

            foreach (string keyPath in regKeys)
            {
                try
                {
                    using (RegistryKey key = Registry.LocalMachine.OpenSubKey(keyPath))
                    {
                        if (key != null)
                        {
                            string installDir = key.GetValue("InstallDir") as string;
                            if (!string.IsNullOrEmpty(installDir))
                            {
                                string candidate = Path.Combine(installDir, "bin", dllName);
                                if (File.Exists(candidate))
                                {
                                    return candidate;
                                }
                            }
                        }
                    }
                }
                catch
                {
                    // Ignore registry access errors
                }
            }

            // 2. Check standard install directories
            string[] dirs =
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "WinFsp", "bin"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WinFsp", "bin"),
                AppDomain.CurrentDomain.BaseDirectory
            };

            foreach (string dir in dirs)
            {
                if (string.IsNullOrEmpty(dir)) continue;
                string candidate = Path.Combine(dir, dllName);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }

            return null;
        }

        public static bool IsWinFspInstalled()
        {
            return FindWinFspDllPath() != null;
        }

        public static void EnsureLoaded()
        {
            lock (LoadLock)
            {
                if (_dllHandle != IntPtr.Zero) return;

                string dllPath = FindWinFspDllPath();
                if (dllPath == null)
                {
                    throw new InvalidOperationException(
                        "WinFsp is not installed on this system. Please install WinFsp from https://winfsp.dev/ and try again.");
                }

                IntPtr handle = LoadLibraryW(dllPath);
                if (handle == IntPtr.Zero)
                {
                    int err = Marshal.GetLastWin32Error();
                    throw new InvalidOperationException(
                        string.Format("Failed to load WinFsp DLL at '{0}' (Win32 error {1}).", dllPath, err));
                }

                FspFileSystemCreate = GetExport<FspFileSystemCreateDelegate>(handle, "FspFileSystemCreate");
                FspFileSystemSetMountPoint = GetExport<FspFileSystemSetMountPointDelegate>(handle, "FspFileSystemSetMountPoint");
                FspFileSystemStartDispatcher = GetExport<FspFileSystemStartDispatcherDelegate>(handle, "FspFileSystemStartDispatcher");
                FspFileSystemStopDispatcher = GetExport<FspFileSystemStopDispatcherDelegate>(handle, "FspFileSystemStopDispatcher");
                FspFileSystemDelete = GetExport<FspFileSystemDeleteDelegate>(handle, "FspFileSystemDelete");
                FspFileSystemAddDirInfo = GetExport<FspFileSystemAddDirInfoDelegate>(handle, "FspFileSystemAddDirInfo");

                _dllHandle = handle;
            }
        }

        private static T GetExport<T>(IntPtr module, string exportName) where T : class
        {
            IntPtr proc = GetProcAddress(module, exportName);
            if (proc == IntPtr.Zero)
            {
                throw new EntryPointNotFoundException("WinFsp export not found: " + exportName);
            }
            return (T)(object)Marshal.GetDelegateForFunctionPointer(proc, typeof(T));
        }

        public static byte[] CreateSecurityDescriptorBytes(string sddl)
        {
            IntPtr sdPtr;
            uint sdSize;
            if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(sddl, 1u, out sdPtr, out sdSize))
            {
                throw new InvalidOperationException("Failed to build Windows security descriptor from SDDL: " + sddl);
            }
            try
            {
                byte[] bytes = new byte[sdSize];
                Marshal.Copy(sdPtr, bytes, 0, (int)sdSize);
                return bytes;
            }
            finally
            {
                LocalFree(sdPtr);
            }
        }
    }
}
