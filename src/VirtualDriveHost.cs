using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace SuperSecretedDrive
{
    public sealed class VirtualDriveHost : IDisposable
    {
        private const uint SectorSize = 4096u;
        private const int RootContextId = 1;

        private readonly DriveConfig _config;
        private readonly VirtualFileEntry[] _files;
        private readonly Dictionary<string, int> _fileLookup;
        private readonly ulong _volumeCreationTime;
        private readonly uint _volumeSerial;
        private readonly byte[] _securityDescriptor;

        private IntPtr _fileSystemHandle = IntPtr.Zero;
        private IntPtr _interfaceBuffer = IntPtr.Zero;
        private bool _isMounted;
        private bool _disposed;

        // Keep strong references to native callbacks so GC never collects them
        private WinFspNative.GetVolumeInfoDelegate _cbGetVolumeInfo;
        private WinFspNative.SetVolumeLabelDelegate _cbSetVolumeLabel;
        private WinFspNative.GetSecurityByNameDelegate _cbGetSecurityByName;
        private WinFspNative.CreateDelegate _cbCreate;
        private WinFspNative.OpenDelegate _cbOpen;
        private WinFspNative.OverwriteDelegate _cbOverwrite;
        private WinFspNative.CleanupDelegate _cbCleanup;
        private WinFspNative.CloseDelegate _cbClose;
        private WinFspNative.ReadDelegate _cbRead;
        private WinFspNative.WriteDelegate _cbWrite;
        private WinFspNative.FlushDelegate _cbFlush;
        private WinFspNative.GetFileInfoDelegate _cbGetFileInfo;
        private WinFspNative.SetBasicInfoDelegate _cbSetBasicInfo;
        private WinFspNative.SetFileSizeDelegate _cbSetFileSize;
        private WinFspNative.CanDeleteDelegate _cbCanDelete;
        private WinFspNative.RenameDelegate _cbRename;
        private WinFspNative.GetSecurityDelegate _cbGetSecurity;
        private WinFspNative.SetSecurityDelegate _cbSetSecurity;
        private WinFspNative.ReadDirectoryDelegate _cbReadDirectory;
        private WinFspNative.GetDirInfoByNameDelegate _cbGetDirInfoByName;

        private long _totalBytesGenerated;
        private long _totalReadOps;

        public bool IsMounted { get { return _isMounted; } }
        public DriveConfig Config { get { return _config; } }
        public VirtualFileEntry[] Files { get { return _files; } }
        public ulong TotalBytesGenerated { get { return (ulong)Interlocked.Read(ref _totalBytesGenerated); } }
        public long TotalReadOps { get { return Interlocked.Read(ref _totalReadOps); } }

        public VirtualDriveHost(DriveConfig config)
        {
            if (config == null) throw new ArgumentNullException("config");
            _config = config;
            _files = FileGenerator.GenerateFiles(config);
            _fileLookup = new Dictionary<string, int>(_files.Length, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < _files.Length; i++)
            {
                _fileLookup[_files[i].Name] = i;
            }

            _volumeCreationTime = (ulong)DateTime.UtcNow.ToFileTimeUtc();
            _volumeSerial = (uint)(config.Seed ^ 0x53534421);

            // Read + Execute for Everyone (read-only enforced at volume level too)
            _securityDescriptor = WinFspNative.CreateSecurityDescriptorBytes("O:BAG:BAD:P(A;;FRFX;;;WD)");
        }

        public void Mount()
        {
            if (_disposed) throw new ObjectDisposedException("VirtualDriveHost");
            if (_isMounted) return;

            WinFspNative.EnsureLoaded();

            WinFspNative.FspVolumeParams volumeParams = WinFspNative.FspVolumeParams.CreateDefault();
            volumeParams.Version = 0; // V0 compatible with WinFsp 1.x and 2.x
            volumeParams.SectorSize = (ushort)SectorSize;
            volumeParams.SectorsPerAllocationUnit = 1;
            volumeParams.MaxComponentLength = 255;
            volumeParams.VolumeCreationTime = _volumeCreationTime;
            volumeParams.VolumeSerialNumber = _volumeSerial;
            volumeParams.FileInfoTimeout = 1000;
            volumeParams.Flags =
                WinFspNative.FLAG_CASE_PRESERVED_NAMES |
                WinFspNative.FLAG_UNICODE_ON_DISK |
                WinFspNative.FLAG_READ_ONLY_VOLUME |
                WinFspNative.FLAG_POST_CLEANUP_WHEN_MODIFIED_ONLY |
                WinFspNative.FLAG_PASS_QUERY_DIRECTORY_FILENAME;
            volumeParams.SetFileSystemName("SSD-FS");

            _interfaceBuffer = BuildInterfaceTable();

            uint status = WinFspNative.FspFileSystemCreate(
                WinFspNative.FSP_FSCTL_DISK_DEVICE_NAME,
                ref volumeParams,
                _interfaceBuffer,
                out _fileSystemHandle);

            if (status != WinFspNative.STATUS_SUCCESS)
            {
                CleanupUnmanaged();
                throw new InvalidOperationException(
                    string.Format("FspFileSystemCreate failed with NTSTATUS 0x{0:X8}. Make sure the WinFsp service/driver is running.", status));
            }

            string mountPoint = NormalizeDriveLetter(_config.DriveLetter);
            status = WinFspNative.FspFileSystemSetMountPoint(_fileSystemHandle, mountPoint);
            if (status != WinFspNative.STATUS_SUCCESS)
            {
                WinFspNative.FspFileSystemDelete(_fileSystemHandle);
                _fileSystemHandle = IntPtr.Zero;
                CleanupUnmanaged();
                throw new InvalidOperationException(
                    string.Format("Failed to mount drive '{0}' (NTSTATUS 0x{1:X8}). The drive letter may already be in use.", mountPoint, status));
            }

            status = WinFspNative.FspFileSystemStartDispatcher(_fileSystemHandle, 0u);
            if (status != WinFspNative.STATUS_SUCCESS)
            {
                WinFspNative.FspFileSystemDelete(_fileSystemHandle);
                _fileSystemHandle = IntPtr.Zero;
                CleanupUnmanaged();
                throw new InvalidOperationException(
                    string.Format("FspFileSystemStartDispatcher failed with NTSTATUS 0x{0:X8}.", status));
            }

            _isMounted = true;
        }

        public void Unmount()
        {
            if (!_isMounted && _fileSystemHandle == IntPtr.Zero) return;

            if (_fileSystemHandle != IntPtr.Zero)
            {
                try
                {
                    if (_isMounted)
                    {
                        WinFspNative.FspFileSystemStopDispatcher(_fileSystemHandle);
                    }
                }
                finally
                {
                    WinFspNative.FspFileSystemDelete(_fileSystemHandle);
                    _fileSystemHandle = IntPtr.Zero;
                    _isMounted = false;
                }
            }

            CleanupUnmanaged();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Unmount();
        }

        private void CleanupUnmanaged()
        {
            if (_interfaceBuffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(_interfaceBuffer);
                _interfaceBuffer = IntPtr.Zero;
            }
        }

        private IntPtr BuildInterfaceTable()
        {
            _cbGetVolumeInfo = OnGetVolumeInfo;
            _cbSetVolumeLabel = OnSetVolumeLabel;
            _cbGetSecurityByName = OnGetSecurityByName;
            _cbCreate = OnCreate;
            _cbOpen = OnOpen;
            _cbOverwrite = OnOverwrite;
            _cbCleanup = OnCleanup;
            _cbClose = OnClose;
            _cbRead = OnRead;
            _cbWrite = OnWrite;
            _cbFlush = OnFlush;
            _cbGetFileInfo = OnGetFileInfo;
            _cbSetBasicInfo = OnSetBasicInfo;
            _cbSetFileSize = OnSetFileSize;
            _cbCanDelete = OnCanDelete;
            _cbRename = OnRename;
            _cbGetSecurity = OnGetSecurity;
            _cbSetSecurity = OnSetSecurity;
            _cbReadDirectory = OnReadDirectory;
            _cbGetDirInfoByName = OnGetDirInfoByName;

            int tableBytes = WinFspNative.IFACE_TOTAL_SLOTS * IntPtr.Size;
            IntPtr ptr = Marshal.AllocHGlobal(tableBytes);
            byte[] zeros = new byte[tableBytes];
            Marshal.Copy(zeros, 0, ptr, tableBytes);

            WriteSlot(ptr, WinFspNative.IFACE_SLOT_GET_VOLUME_INFO, _cbGetVolumeInfo);
            WriteSlot(ptr, WinFspNative.IFACE_SLOT_SET_VOLUME_LABEL, _cbSetVolumeLabel);
            WriteSlot(ptr, WinFspNative.IFACE_SLOT_GET_SECURITY_BY_NAME, _cbGetSecurityByName);
            WriteSlot(ptr, WinFspNative.IFACE_SLOT_CREATE, _cbCreate);
            WriteSlot(ptr, WinFspNative.IFACE_SLOT_OPEN, _cbOpen);
            WriteSlot(ptr, WinFspNative.IFACE_SLOT_OVERWRITE, _cbOverwrite);
            WriteSlot(ptr, WinFspNative.IFACE_SLOT_CLEANUP, _cbCleanup);
            WriteSlot(ptr, WinFspNative.IFACE_SLOT_CLOSE, _cbClose);
            WriteSlot(ptr, WinFspNative.IFACE_SLOT_READ, _cbRead);
            WriteSlot(ptr, WinFspNative.IFACE_SLOT_WRITE, _cbWrite);
            WriteSlot(ptr, WinFspNative.IFACE_SLOT_FLUSH, _cbFlush);
            WriteSlot(ptr, WinFspNative.IFACE_SLOT_GET_FILE_INFO, _cbGetFileInfo);
            WriteSlot(ptr, WinFspNative.IFACE_SLOT_SET_BASIC_INFO, _cbSetBasicInfo);
            WriteSlot(ptr, WinFspNative.IFACE_SLOT_SET_FILE_SIZE, _cbSetFileSize);
            WriteSlot(ptr, WinFspNative.IFACE_SLOT_CAN_DELETE, _cbCanDelete);
            WriteSlot(ptr, WinFspNative.IFACE_SLOT_RENAME, _cbRename);
            WriteSlot(ptr, WinFspNative.IFACE_SLOT_GET_SECURITY, _cbGetSecurity);
            WriteSlot(ptr, WinFspNative.IFACE_SLOT_SET_SECURITY, _cbSetSecurity);
            WriteSlot(ptr, WinFspNative.IFACE_SLOT_READ_DIRECTORY, _cbReadDirectory);
            WriteSlot(ptr, WinFspNative.IFACE_SLOT_GET_DIR_INFO_BY_NAME, _cbGetDirInfoByName);

            return ptr;
        }

        private static void WriteSlot(IntPtr basePtr, int slotIndex, Delegate callback)
        {
            IntPtr fnPtr = Marshal.GetFunctionPointerForDelegate(callback);
            Marshal.WriteIntPtr(basePtr, slotIndex * IntPtr.Size, fnPtr);
        }

        private static string NormalizeDriveLetter(string driveLetter)
        {
            if (string.IsNullOrEmpty(driveLetter)) return "S:";
            string s = driveLetter.Trim().TrimEnd('\\');
            if (s.Length == 1) return s.ToUpperInvariant() + ":";
            return s.ToUpperInvariant();
        }

        private bool TryResolvePath(string fileName, out bool isRoot, out int fileIndex)
        {
            isRoot = false;
            fileIndex = -1;

            if (string.IsNullOrEmpty(fileName) || fileName == "\\")
            {
                isRoot = true;
                return true;
            }

            string trimmed = fileName;
            if (trimmed.StartsWith("\\"))
            {
                trimmed = trimmed.Substring(1);
            }

            // Flat virtual drive: no subdirectories
            if (trimmed.IndexOf('\\') >= 0)
            {
                return false;
            }

            return _fileLookup.TryGetValue(trimmed, out fileIndex);
        }

        private WinFspNative.FspFileInfo BuildRootFileInfo()
        {
            WinFspNative.FspFileInfo info = new WinFspNative.FspFileInfo();
            info.FileAttributes = WinFspNative.FILE_ATTRIBUTE_DIRECTORY | WinFspNative.FILE_ATTRIBUTE_READONLY;
            info.ReparseTag = 0;
            info.AllocationSize = 0;
            info.FileSize = 0;
            info.CreationTime = _volumeCreationTime;
            info.LastAccessTime = _volumeCreationTime;
            info.LastWriteTime = _volumeCreationTime;
            info.ChangeTime = _volumeCreationTime;
            info.IndexNumber = 1UL;
            info.HardLinks = 0;
            info.EaSize = 0;
            return info;
        }

        private WinFspNative.FspFileInfo BuildEntryFileInfo(VirtualFileEntry entry)
        {
            WinFspNative.FspFileInfo info = new WinFspNative.FspFileInfo();
            info.FileAttributes = WinFspNative.FILE_ATTRIBUTE_ARCHIVE | WinFspNative.FILE_ATTRIBUTE_READONLY;
            info.ReparseTag = 0;
            info.FileSize = entry.Size;
            info.AllocationSize = AlignUp(entry.Size, SectorSize);
            info.CreationTime = entry.CreationTime;
            info.LastAccessTime = entry.LastAccessTime;
            info.LastWriteTime = entry.LastWriteTime;
            info.ChangeTime = entry.LastWriteTime;
            info.IndexNumber = entry.IndexNumber;
            info.HardLinks = 0;
            info.EaSize = 0;
            return info;
        }

        private static ulong AlignUp(ulong value, ulong alignment)
        {
            if (value == 0) return 0;
            ulong rem = value % alignment;
            if (rem == 0) return value;
            ulong add = alignment - rem;
            if (ulong.MaxValue - value < add) return value;
            return value + add;
        }

        // ---------------- WinFsp Callbacks ----------------

        internal uint OnGetVolumeInfo(IntPtr fileSystem, IntPtr volumeInfoPtr)
        {
            WinFspNative.FspVolumeInfo vol = new WinFspNative.FspVolumeInfo();
            vol.TotalSize = AlignUp(_config.TotalSizeBytes, SectorSize);
            if (vol.TotalSize < SectorSize) vol.TotalSize = SectorSize;
            vol.FreeSize = 0UL; // Read-only virtual drive

            string label = string.IsNullOrEmpty(_config.VolumeLabel) ? "PRIVATESS" : _config.VolumeLabel;
            if (label.Length > 32) label = label.Substring(0, 32);

            vol.VolumeLabel = new char[32];
            label.CopyTo(0, vol.VolumeLabel, 0, label.Length);
            vol.VolumeLabelLength = (ushort)(label.Length * 2);

            Marshal.StructureToPtr(vol, volumeInfoPtr, false);
            return WinFspNative.STATUS_SUCCESS;
        }

        internal uint OnSetVolumeLabel(IntPtr fileSystem, string volumeLabel, IntPtr volumeInfoPtr)
        {
            return WinFspNative.STATUS_MEDIA_WRITE_PROTECTED;
        }

        internal uint OnWrite(
            IntPtr fileSystem,
            IntPtr fileContext,
            IntPtr buffer,
            ulong offset,
            uint length,
            bool writeToEndOfFile,
            bool constrainedIo,
            out uint bytesTransferred,
            IntPtr fileInfoPtr)
        {
            bytesTransferred = 0u;
            return WinFspNative.STATUS_MEDIA_WRITE_PROTECTED;
        }

        internal uint OnFlush(IntPtr fileSystem, IntPtr fileContext, IntPtr fileInfoPtr)
        {
            if (fileContext != IntPtr.Zero && fileInfoPtr != IntPtr.Zero)
            {
                return OnGetFileInfo(fileSystem, fileContext, fileInfoPtr);
            }
            return WinFspNative.STATUS_SUCCESS;
        }

        internal uint OnSetBasicInfo(
            IntPtr fileSystem,
            IntPtr fileContext,
            uint fileAttributes,
            ulong creationTime,
            ulong lastAccessTime,
            ulong lastWriteTime,
            ulong changeTime,
            IntPtr fileInfoPtr)
        {
            return WinFspNative.STATUS_MEDIA_WRITE_PROTECTED;
        }

        internal uint OnSetFileSize(
            IntPtr fileSystem,
            IntPtr fileContext,
            ulong newSize,
            bool setAllocationSize,
            IntPtr fileInfoPtr)
        {
            return WinFspNative.STATUS_MEDIA_WRITE_PROTECTED;
        }

        internal uint OnCanDelete(IntPtr fileSystem, IntPtr fileContext, string fileName)
        {
            return WinFspNative.STATUS_MEDIA_WRITE_PROTECTED;
        }

        internal uint OnRename(
            IntPtr fileSystem,
            IntPtr fileContext,
            string fileName,
            string newFileName,
            bool replaceIfExists)
        {
            return WinFspNative.STATUS_MEDIA_WRITE_PROTECTED;
        }

        internal uint OnSetSecurity(
            IntPtr fileSystem,
            IntPtr fileContext,
            uint securityInformation,
            IntPtr modificationDescriptor)
        {
            return WinFspNative.STATUS_MEDIA_WRITE_PROTECTED;
        }

        internal uint OnGetSecurityByName(
            IntPtr fileSystem,
            string fileName,
            IntPtr pFileAttributes,
            IntPtr securityDescriptor,
            IntPtr pSecurityDescriptorSize)
        {
            bool isRoot;
            int fileIndex;
            if (!TryResolvePath(fileName, out isRoot, out fileIndex))
            {
                return WinFspNative.STATUS_OBJECT_NAME_NOT_FOUND;
            }

            if (pFileAttributes != IntPtr.Zero)
            {
                uint attrs = isRoot
                    ? (WinFspNative.FILE_ATTRIBUTE_DIRECTORY | WinFspNative.FILE_ATTRIBUTE_READONLY)
                    : (WinFspNative.FILE_ATTRIBUTE_ARCHIVE | WinFspNative.FILE_ATTRIBUTE_READONLY);
                Marshal.WriteInt32(pFileAttributes, unchecked((int)attrs));
            }

            return CopySecurityDescriptor(securityDescriptor, pSecurityDescriptorSize);
        }

        internal uint OnCreate(
            IntPtr fileSystem,
            string fileName,
            uint createOptions,
            uint grantedAccess,
            uint fileAttributes,
            IntPtr securityDescriptor,
            ulong allocationSize,
            out IntPtr pFileContext,
            IntPtr fileInfoPtr)
        {
            pFileContext = IntPtr.Zero;
            return WinFspNative.STATUS_MEDIA_WRITE_PROTECTED;
        }

        internal uint OnOverwrite(
            IntPtr fileSystem,
            IntPtr fileContext,
            uint fileAttributes,
            bool replaceFileAttributes,
            ulong allocationSize,
            IntPtr fileInfoPtr)
        {
            return WinFspNative.STATUS_MEDIA_WRITE_PROTECTED;
        }

        internal uint OnOpen(
            IntPtr fileSystem,
            string fileName,
            uint createOptions,
            uint grantedAccess,
            out IntPtr pFileContext,
            IntPtr fileInfoPtr)
        {
            pFileContext = IntPtr.Zero;

            bool isRoot;
            int fileIndex;
            if (!TryResolvePath(fileName, out isRoot, out fileIndex))
            {
                return WinFspNative.STATUS_OBJECT_NAME_NOT_FOUND;
            }

            if (isRoot)
            {
                if ((createOptions & WinFspNative.FILE_NON_DIRECTORY_FILE) != 0)
                {
                    return WinFspNative.STATUS_FILE_IS_A_DIRECTORY;
                }
                pFileContext = new IntPtr(RootContextId);
                if (fileInfoPtr != IntPtr.Zero)
                {
                    Marshal.StructureToPtr(BuildRootFileInfo(), fileInfoPtr, false);
                }
                return WinFspNative.STATUS_SUCCESS;
            }
            else
            {
                if ((createOptions & WinFspNative.FILE_DIRECTORY_FILE) != 0)
                {
                    return WinFspNative.STATUS_NOT_A_DIRECTORY;
                }
                pFileContext = new IntPtr(fileIndex + 2);
                if (fileInfoPtr != IntPtr.Zero)
                {
                    Marshal.StructureToPtr(BuildEntryFileInfo(_files[fileIndex]), fileInfoPtr, false);
                }
                return WinFspNative.STATUS_SUCCESS;
            }
        }

        internal void OnCleanup(IntPtr fileSystem, IntPtr fileContext, string fileName, uint flags)
        {
            // Read-only virtual drive: nothing to clean up
        }

        internal void OnClose(IntPtr fileSystem, IntPtr fileContext)
        {
            // Context is an integer ID; nothing to free
        }

        internal uint OnRead(
            IntPtr fileSystem,
            IntPtr fileContext,
            IntPtr buffer,
            ulong offset,
            uint length,
            out uint bytesTransferred)
        {
            bytesTransferred = 0u;
            int ctx = fileContext.ToInt32();
            if (ctx < 2 || ctx - 2 >= _files.Length)
            {
                return WinFspNative.STATUS_INVALID_DEVICE_REQUEST;
            }

            VirtualFileEntry entry = _files[ctx - 2];
            if (offset >= entry.Size)
            {
                return WinFspNative.STATUS_END_OF_FILE;
            }

            ulong remaining = entry.Size - offset;
            int toRead = (int)Math.Min((ulong)length, remaining);
            if (toRead <= 0)
            {
                return WinFspNative.STATUS_SUCCESS;
            }

            const int MaxChunk = 65536;
            int bufSize = Math.Min(toRead, MaxChunk);
            byte[] temp = new byte[bufSize];

            int copied = 0;
            while (copied < toRead)
            {
                int chunkLen = Math.Min(bufSize, toRead - copied);
                ContentGenerator.FillBuffer(entry, offset + (ulong)copied, temp, 0, chunkLen);
                Marshal.Copy(temp, 0, IntPtr.Add(buffer, copied), chunkLen);
                copied += chunkLen;
            }

            bytesTransferred = (uint)toRead;
            Interlocked.Add(ref _totalBytesGenerated, toRead);
            Interlocked.Increment(ref _totalReadOps);
            return WinFspNative.STATUS_SUCCESS;
        }

        internal uint OnGetFileInfo(IntPtr fileSystem, IntPtr fileContext, IntPtr fileInfoPtr)
        {
            int ctx = fileContext.ToInt32();
            if (ctx == RootContextId)
            {
                Marshal.StructureToPtr(BuildRootFileInfo(), fileInfoPtr, false);
                return WinFspNative.STATUS_SUCCESS;
            }

            int idx = ctx - 2;
            if (idx < 0 || idx >= _files.Length)
            {
                return WinFspNative.STATUS_INVALID_PARAMETER;
            }

            Marshal.StructureToPtr(BuildEntryFileInfo(_files[idx]), fileInfoPtr, false);
            return WinFspNative.STATUS_SUCCESS;
        }

        internal uint OnGetSecurity(
            IntPtr fileSystem,
            IntPtr fileContext,
            IntPtr securityDescriptor,
            IntPtr pSecurityDescriptorSize)
        {
            return CopySecurityDescriptor(securityDescriptor, pSecurityDescriptorSize);
        }

        internal uint OnReadDirectory(
            IntPtr fileSystem,
            IntPtr fileContext,
            string pattern,
            string marker,
            IntPtr buffer,
            uint bufferLength,
            out uint bytesTransferred)
        {
            bytesTransferred = 0u;
            if (fileContext.ToInt32() != RootContextId)
            {
                return WinFspNative.STATUS_NOT_A_DIRECTORY;
            }

            // Entry index space: -2 = ".", -1 = "..", 0.._files.Length-1 = files
            int startIndex;
            if (string.IsNullOrEmpty(marker))
            {
                startIndex = -2;
            }
            else if (marker == ".")
            {
                startIndex = -1;
            }
            else if (marker == "..")
            {
                startIndex = 0;
            }
            else
            {
                startIndex = FindNextIndexAfterMarker(marker);
            }

            // Allocate a single reusable scratch buffer large enough for any filename
            const int MaxDirInfoBytes = WinFspNative.DIR_INFO_HEADER_SIZE + 512;
            IntPtr dirInfoPtr = Marshal.AllocHGlobal(MaxDirInfoBytes);
            try
            {
                for (int i = startIndex; i < _files.Length; i++)
                {
                    string name;
                    WinFspNative.FspFileInfo info;

                    if (i == -2)
                    {
                        name = ".";
                        info = BuildRootFileInfo();
                    }
                    else if (i == -1)
                    {
                        name = "..";
                        info = BuildRootFileInfo();
                    }
                    else
                    {
                        VirtualFileEntry entry = _files[i];
                        name = entry.Name;
                        info = BuildEntryFileInfo(entry);
                    }

                    WriteDirInfo(dirInfoPtr, name, info);
                    if (!WinFspNative.FspFileSystemAddDirInfo(dirInfoPtr, buffer, bufferLength, ref bytesTransferred))
                    {
                        return WinFspNative.STATUS_SUCCESS;
                    }
                }

                // Append EOF marker
                WinFspNative.FspFileSystemAddDirInfo(IntPtr.Zero, buffer, bufferLength, ref bytesTransferred);
                return WinFspNative.STATUS_SUCCESS;
            }
            finally
            {
                Marshal.FreeHGlobal(dirInfoPtr);
            }
        }

        internal uint OnGetDirInfoByName(
            IntPtr fileSystem,
            IntPtr fileContext,
            string fileName,
            IntPtr dirInfoPtr)
        {
            if (fileContext.ToInt32() != RootContextId)
            {
                return WinFspNative.STATUS_NOT_A_DIRECTORY;
            }

            int idx;
            if (string.IsNullOrEmpty(fileName) || !_fileLookup.TryGetValue(fileName, out idx))
            {
                return WinFspNative.STATUS_OBJECT_NAME_NOT_FOUND;
            }

            VirtualFileEntry entry = _files[idx];
            WriteDirInfo(dirInfoPtr, entry.Name, BuildEntryFileInfo(entry));
            return WinFspNative.STATUS_SUCCESS;
        }

        private int FindNextIndexAfterMarker(string marker)
        {
            // Binary search in sorted _files array
            int lo = 0;
            int hi = _files.Length - 1;
            while (lo <= hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                int cmp = StringComparer.OrdinalIgnoreCase.Compare(_files[mid].Name, marker);
                if (cmp <= 0)
                {
                    lo = mid + 1;
                }
                else
                {
                    hi = mid - 1;
                }
            }
            return lo;
        }

        private static void WriteDirInfo(IntPtr dirInfoPtr, string name, WinFspNative.FspFileInfo fileInfo)
        {
            byte[] nameBytes = Encoding.Unicode.GetBytes(name);
            WinFspNative.FspDirInfoHeader header = new WinFspNative.FspDirInfoHeader();
            header.Size = (ushort)(WinFspNative.DIR_INFO_HEADER_SIZE + nameBytes.Length);
            header.FileInfo = fileInfo;
            header.NextOffset = 0;
            header.Pad1 = 0;
            header.Pad2 = 0;

            Marshal.StructureToPtr(header, dirInfoPtr, false);
            Marshal.Copy(nameBytes, 0, IntPtr.Add(dirInfoPtr, WinFspNative.DIR_INFO_HEADER_SIZE), nameBytes.Length);
        }

        private uint CopySecurityDescriptor(IntPtr securityDescriptor, IntPtr pSecurityDescriptorSize)
        {
            if (pSecurityDescriptorSize == IntPtr.Zero)
            {
                return WinFspNative.STATUS_SUCCESS;
            }

            long required = _securityDescriptor.Length;
            long available = Marshal.ReadIntPtr(pSecurityDescriptorSize).ToInt64();
            Marshal.WriteIntPtr(pSecurityDescriptorSize, new IntPtr(required));

            if (securityDescriptor == IntPtr.Zero)
            {
                return WinFspNative.STATUS_SUCCESS;
            }

            if (available < required)
            {
                return WinFspNative.STATUS_BUFFER_OVERFLOW;
            }

            Marshal.Copy(_securityDescriptor, 0, securityDescriptor, _securityDescriptor.Length);
            return WinFspNative.STATUS_SUCCESS;
        }
    }
}
