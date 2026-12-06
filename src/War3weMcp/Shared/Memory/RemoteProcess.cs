using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using War3weMcp.Exceptions;
using War3weMcp.Extensions;
using War3weMcp.Shared.Interop;

namespace War3weMcp.Shared.Memory;

/// <summary>
/// The World Editor process opened for memory access, with one scratch block reserved in it.
/// The block stages the structures that cross-process control messages point to, the text they
/// return, and long string values. It is reserved once per connection, never per edit.
/// </summary>
public sealed class RemoteProcess : IDisposable
{
    public const int ScratchSize = 0x10000;
    /// <summary>Offset of the text buffer that control messages fill (up to the long string area).</summary>
    public const int TextBufferOffset = 1024;
    /// <summary>Offset where long string values are staged.</summary>
    public const int LongStringOffset = 0x1000;

    private const int PageSize = 0x1000;
    private const long MaximumScannedRegionSize = 512L << 20;
    private const long UserAddressSpaceEnd = 1L << 47;

    private readonly IntPtr processHandle;
    private bool disposed;

    public RemoteProcess(uint processId)
    {
        ProcessId = processId;
        processHandle = NativeMethods.OpenProcess(ProcessAccess.All, false, processId);
        if (processHandle == IntPtr.Zero)
        {
            throw new EditorAccessDeniedException(Marshal.GetLastWin32Error());
        }
        ScratchAddress = (long)NativeMethods.VirtualAllocEx(processHandle, IntPtr.Zero, ScratchSize,
            MemoryAllocation.CommitAndReserve, MemoryProtection.ReadWrite);
        if (ScratchAddress == 0)
        {
            var error = Marshal.GetLastWin32Error();
            NativeMethods.CloseHandle(processHandle);
            throw new EditorException($"Could not reserve memory in the World Editor process (Windows error {error}).");
        }
    }

    public uint ProcessId { get; }

    /// <summary>Start of the scratch block; control message structures are staged here.</summary>
    public long ScratchAddress { get; }

    public long TextBufferAddress => ScratchAddress + TextBufferOffset;

    public long LongStringAddress => ScratchAddress + LongStringOffset;

    public bool HasExited =>
        !NativeMethods.GetExitCodeProcess(processHandle, out var exitCode) || exitCode != 259; // STILL_ACTIVE

    /// <summary>Reads memory, or returns null when it is not readable.</summary>
    public byte[]? TryRead(long address, int count)
    {
        var buffer = new byte[count];
        if (!NativeMethods.ReadProcessMemory(processHandle, (IntPtr)address, buffer, (nuint)count, out var bytesRead))
        {
            return null;
        }
        return bytesRead == (nuint)count ? buffer : buffer[..(int)bytesRead];
    }

    /// <summary>Reads memory; fails if it is not readable (the editor closed, or a stale pointer).</summary>
    public byte[] Read(long address, int count)
    {
        var bytes = TryRead(address, count);
        if (bytes is null || bytes.Length < count)
        {
            throw HasExited
                ? new EditorConnectionLostException("the editor process exited")
                : new EditorException($"Could not read World Editor memory at 0x{address:X} — the editor's state changed; "
                                      + "run refresh and retry.");
        }
        return bytes;
    }

    public void Write(long address, byte[] bytes)
    {
        if (!NativeMethods.WriteProcessMemory(processHandle, (IntPtr)address, bytes, (nuint)bytes.Length, out _))
        {
            throw HasExited
                ? new EditorConnectionLostException("the editor process exited")
                : new EditorException($"Could not write World Editor memory at 0x{address:X}.");
        }
    }

    /// <summary>Writes a structure at the start of the scratch block and returns its address.</summary>
    public long StageStructure(byte[] structure)
    {
        Write(ScratchAddress, structure);
        return ScratchAddress;
    }

    /// <summary>
    /// Reads a UTF-16 string, stopping at the first even-aligned null character (an ASCII
    /// character's zero high byte must not end it). Reads page by page, so a string near the end
    /// of a memory region is still read.
    /// </summary>
    public string ReadUtf16String(long address, int maximumBytes = 512)
    {
        var collected = new List<byte>(Math.Min(maximumBytes, 256));
        var position = address;
        while (collected.Count < maximumBytes)
        {
            var untilPageEnd = (int)(PageSize - position % PageSize);
            var chunkSize = Math.Min(untilPageEnd, maximumBytes - collected.Count);
            var chunk = TryRead(position, chunkSize);
            if (chunk is null || chunk.Length == 0)
            {
                break;
            }
            for (var index = 0; index + 1 < chunk.Length; index += 2)
            {
                if (chunk[index] == 0 && chunk[index + 1] == 0)
                {
                    return Encoding.Unicode.GetString(collected.ToArray());
                }
                collected.Add(chunk[index]);
                collected.Add(chunk[index + 1]);
            }
            position += chunk.Length;
        }
        return Encoding.Unicode.GetString(collected.ToArray());
    }

    /// <summary>Addresses of <paramref name="pattern"/> in the process's committed, private, writable memory.</summary>
    public List<long> Scan(byte[] pattern)
    {
        var hits = new List<long>();
        long address = 0;
        byte[] buffer = [];
        var informationSize = (nuint)Marshal.SizeOf<MemoryBasicInformation>();
        while (address < UserAddressSpaceEnd
               && NativeMethods.VirtualQueryEx(processHandle, (IntPtr)address, out var region, informationSize) != 0)
        {
            var regionSize = (long)region.RegionSize;
            var scannable = region.State == MemoryAllocation.Committed
                            && region.Type == MemoryAllocation.Private
                            && region.Protect is MemoryProtection.ReadWrite or MemoryProtection.ExecuteReadWrite
                            && regionSize <= MaximumScannedRegionSize;
            if (scannable)
            {
                if (buffer.Length < regionSize)
                {
                    buffer = new byte[regionSize];
                }
                if (NativeMethods.ReadProcessMemory(processHandle, (IntPtr)(long)region.BaseAddress, buffer,
                        (nuint)regionSize, out var bytesRead))
                {
                    hits.AddRange(buffer.IndexesOf(pattern, (int)bytesRead)
                        .Select(offset => (long)region.BaseAddress + offset));
                }
            }
            address = (long)region.BaseAddress + regionSize;
        }
        return hits;
    }

    /// <summary>Full path of the process's executable.</summary>
    public string GetImagePath()
    {
        var buffer = new char[1024];
        var size = (uint)buffer.Length;
        return NativeMethods.QueryFullProcessImageNameW(processHandle, 0, buffer, ref size)
            ? new string(buffer, 0, (int)size)
            : "";
    }

    /// <summary>The executable's file version, e.g. "2.0.3.23128".</summary>
    public string GetFileVersion()
    {
        var imagePath = GetImagePath();
        if (imagePath.Length == 0)
        {
            return "unknown";
        }
        var version = FileVersionInfo.GetVersionInfo(imagePath);
        return $"{version.FileMajorPart}.{version.FileMinorPart}.{version.FileBuildPart}.{version.FilePrivatePart}";
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }
        disposed = true;
        // Nothing in the editor points into the scratch block between operations: every staged
        // clipboard value is restored right after its paste.
        NativeMethods.VirtualFreeEx(processHandle, (IntPtr)ScratchAddress, 0, MemoryAllocation.Release);
        NativeMethods.CloseHandle(processHandle);
    }
}
