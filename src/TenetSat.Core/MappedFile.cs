using System.IO.MemoryMappedFiles;

namespace TenetSat;

/// <summary>Read-only memory mapping of a whole file. An empty file maps to length 0.</summary>
public sealed unsafe class MappedFile : IDisposable
{
    private readonly Microsoft.Win32.SafeHandles.SafeFileHandle _file;
    private readonly MemoryMappedFile? _mmf;
    private MemoryMappedViewAccessor? _view;
    private byte* _ptr;

    public byte* Ptr => _ptr;
    public long Length { get; }

    public MappedFile(string path)
    {
        // The length comes from the open file: FileInfo.Length on a symbolic link is the link's own size.
        var handle = _file = File.OpenHandle(path);
        Length = RandomAccess.GetLength(handle);
        if (Length == 0) { handle.Dispose(); return; }
        _mmf = MemoryMappedFile.CreateFromFile(handle, null, 0, MemoryMappedFileAccess.Read, HandleInheritability.None, leaveOpen: false);
        MapRemaining(0);
    }

    // The mapping owns the open handle, so reads use the same file even
    // if the path has been replaced since format detection.
    internal void ReadExactly(long offset, Span<byte> bytes)
    {
        while (!bytes.IsEmpty)
        {
            int n = RandomAccess.Read(_file, bytes, offset);
            if (n == 0) throw new EndOfStreamException();
            bytes = bytes[n..];
            offset += n;
        }
    }

    // Only the sequential reader may advance. All previous pointers become invalid.
    internal void MapRemaining(long offset)
    {
        ReleaseView();
        _view = _mmf!.CreateViewAccessor(offset, Length - offset, MemoryMappedFileAccess.Read);
        _view.SafeMemoryMappedViewHandle.AcquirePointer(ref _ptr);
        _ptr += _view.PointerOffset;
    }

    private void ReleaseView()
    {
        if (_view is not null)
        {
            if (_ptr != null) _view.SafeMemoryMappedViewHandle.ReleasePointer();
            _ptr = null;
            _view.Dispose();
            _view = null;
        }
    }

    public void Dispose()
    {
        ReleaseView();
        _mmf?.Dispose();
    }
}
