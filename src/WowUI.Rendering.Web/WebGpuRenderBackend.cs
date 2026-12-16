using System.Buffers.Binary;
using System.Text;
using WowUI.Core;
using WowUI.Rendering.Abstractions;

namespace WowUI.Rendering.Web;

/// <summary>
/// Encodes WowUI DisplayList IR into a compact binary stream inside WASM Linear Memory
/// so browser WebGPU/WebGL2 consumes an entire frame in 1 [JSImport] crossing (zero DOM bridge).
/// </summary>
public sealed class WebGpuRenderBackend : IRenderBackend
{
    private byte[] _commandBuffer = new byte[8192];
    private int _encodedLength;
    private int _submittedFrames;

    public string BackendName => "WebGPU/WebGL2 (DisplayList Binary Batch)";
    public RenderExecutionMode ExecutionMode => RenderExecutionMode.SingleThreaded;
    public ReadOnlySpan<byte> LastEncodedFrame => _commandBuffer.AsSpan(0, _encodedLength);

    public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor)
    {
        _submittedFrames++;
        _encodedLength = EncodeDisplayList(displayList, viewportWidth, viewportHeight, scaleFactor);
        // Browser runtime invokes [JSImport] SubmitCommandBuffer(ptr, _encodedLength) onto WebGPU/WebGL2 canvas.
    }

    public int EncodeDisplayList(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor)
    {
        var offset = 0;
        EnsureCapacity(offset + 20);
        // Header: magic 'WOW1' + viewport + scale + commandCount
        _commandBuffer[offset++] = (byte)'W';
        _commandBuffer[offset++] = (byte)'O';
        _commandBuffer[offset++] = (byte)'W';
        _commandBuffer[offset++] = 1;
        BinaryPrimitives.WriteSingleLittleEndian(_commandBuffer.AsSpan(offset), viewportWidth); offset += 4;
        BinaryPrimitives.WriteSingleLittleEndian(_commandBuffer.AsSpan(offset), viewportHeight); offset += 4;
        BinaryPrimitives.WriteSingleLittleEndian(_commandBuffer.AsSpan(offset), scaleFactor); offset += 4;
        BinaryPrimitives.WriteInt32LittleEndian(_commandBuffer.AsSpan(offset), displayList.CommandCount); offset += 4;

        var commands = displayList.Commands;
        for (var i = 0; i < commands.Count; i++)
        {
            var cmd = commands[i];
            var textBytesLen = cmd.Text is not null ? Encoding.UTF8.GetByteCount(cmd.Text) : 0;
            EnsureCapacity(offset + 37 + textBytesLen);

            _commandBuffer[offset++] = (byte)cmd.Kind;
            BinaryPrimitives.WriteSingleLittleEndian(_commandBuffer.AsSpan(offset), cmd.Rect.X); offset += 4;
            BinaryPrimitives.WriteSingleLittleEndian(_commandBuffer.AsSpan(offset), cmd.Rect.Y); offset += 4;
            BinaryPrimitives.WriteSingleLittleEndian(_commandBuffer.AsSpan(offset), cmd.Rect.Width); offset += 4;
            BinaryPrimitives.WriteSingleLittleEndian(_commandBuffer.AsSpan(offset), cmd.Rect.Height); offset += 4;
            BinaryPrimitives.WriteUInt32LittleEndian(_commandBuffer.AsSpan(offset), cmd.ColorRgba); offset += 4;
            BinaryPrimitives.WriteSingleLittleEndian(_commandBuffer.AsSpan(offset), cmd.Radius); offset += 4;
            BinaryPrimitives.WriteSingleLittleEndian(_commandBuffer.AsSpan(offset), cmd.StrokeWidth); offset += 4;
            BinaryPrimitives.WriteSingleLittleEndian(_commandBuffer.AsSpan(offset), cmd.FontSize); offset += 4;
            BinaryPrimitives.WriteInt32LittleEndian(_commandBuffer.AsSpan(offset), textBytesLen); offset += 4;

            if (textBytesLen > 0 && cmd.Text is not null)
            {
                Encoding.UTF8.GetBytes(cmd.Text, _commandBuffer.AsSpan(offset, textBytesLen));
                offset += textBytesLen;
            }
        }

        return offset;
    }

    public GpuCacheStats GetCacheStats() => new(
        BackendName: BackendName,
        CachedDisplayLists: _submittedFrames > 0 ? 1 : 0,
        CachedParagraphs: 0,
        CachedTextures: 0,
        EstimatedGpuMemoryBytes: _encodedLength);

    private void EnsureCapacity(int required)
    {
        if (required <= _commandBuffer.Length) return;
        var next = _commandBuffer.Length * 2;
        while (next < required) next *= 2;
        Array.Resize(ref _commandBuffer, next);
    }

    public void Dispose() { }
}
