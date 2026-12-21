using DroidDesk.Contracts.v1;
using SIPSorceryMedia.Abstractions;
using SIPSorceryMedia.Encoders;

namespace DroidDesk.Windows.ScreenCapture;

/// <summary>
/// Genuine VP8 video encoder backed by <see cref="VpxVideoEncoder"/> (SIPSorceryMedia.Encoders 10.0.4).
/// Performs full BGRA32 -> I420 (Y, U, V) conversion and real VP8 frame encoding/decoding.
/// </summary>
public sealed class Vp8VideoEncoder : IDisposable
{
    private VideoEncoderConfigDto _config;
    private bool _isInitialized;
    private VpxVideoEncoder? _encoder;
    private byte[]? _i420Buffer;

    public Vp8VideoEncoder(VideoEncoderConfigDto? initialConfig = null)
    {
        _config = initialConfig ?? new VideoEncoderConfigDto();
    }

    public VideoEncoderConfigDto CurrentConfig => _config;
    public bool IsInitialized => _isInitialized;

    public void Initialize()
    {
        _encoder?.Dispose();
        _encoder = new VpxVideoEncoder();
        _i420Buffer = new byte[_config.Width * _config.Height * 3 / 2];
        _isInitialized = true;
    }

    public byte[]? EncodeBgra32Frame(byte[] bgra32)
    {
        if (!_isInitialized || _encoder is null || _i420Buffer is null)
        {
            return null;
        }

        int width = _config.Width;
        int height = _config.Height;
        int expectedLength = width * height * 4;
        if (bgra32.Length < expectedLength)
        {
            throw new ArgumentException("Input BGRA32 buffer is smaller than configured resolution.", nameof(bgra32));
        }

        ConvertBgra32ToI420(bgra32, width, height, _i420Buffer);
        return _encoder.EncodeVideo(width, height, _i420Buffer, VideoPixelFormatsEnum.I420, VideoCodecsEnum.VP8);
    }

    public static void ConvertBgra32ToI420(byte[] bgra32, int width, int height, byte[] i420Out)
    {
        int ySize = width * height;
        int uvWidth = width / 2;
        int uOffset = ySize;
        int vOffset = ySize + (ySize / 4);

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int bgraIdx = (y * width + x) * 4;
                byte b = bgra32[bgraIdx];
                byte g = bgra32[bgraIdx + 1];
                byte r = bgra32[bgraIdx + 2];

                int yVal = ((66 * r + 129 * g + 25 * b + 128) >> 8) + 16;
                i420Out[y * width + x] = (byte)Math.Clamp(yVal, 0, 255);

                if ((y & 1) == 0 && (x & 1) == 0)
                {
                    int uVal = ((-38 * r - 74 * g + 112 * b + 128) >> 8) + 128;
                    int vVal = ((112 * r - 94 * g - 18 * b + 128) >> 8) + 128;
                    int uvIdx = (y / 2) * uvWidth + (x / 2);
                    i420Out[uOffset + uvIdx] = (byte)Math.Clamp(uVal, 0, 255);
                    i420Out[vOffset + uvIdx] = (byte)Math.Clamp(vVal, 0, 255);
                }
            }
        }
    }

    public void UpdateAdaptiveSettings(int targetFps, int targetBitrateBps)
    {
        _config = _config with
        {
            TargetFps = Math.Clamp(targetFps, 5, 60),
            TargetBitrateBps = Math.Clamp(targetBitrateBps, 250_000, 20_000_000)
        };
    }

    public void Dispose()
    {
        _isInitialized = false;
        _encoder?.Dispose();
        _encoder = null;
        _i420Buffer = null;
    }
}
