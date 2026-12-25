using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EveryPlayer.Core;

namespace EveryPlayer;

/// <summary>
/// Shows the pictures of a video. They are copied into an ordinary bitmap, no larger than needed, so that rounded
/// corners and everything else in WPF works on them. Nothing is copied while the view is not visible.
/// </summary>
public sealed class VideoView : Image
{
    private const int LargestWidth = 1920, LargestHeight = 1080;

    private readonly IVideoSource _source;
    private WriteableBitmap? _bitmap;
    private byte[] _pixels = [];
    private volatile bool _wanted;
    private int _busy;
    private int _areaWidth = 640; // physical pixels, read from the player's thread
    private int _areaHeight = 360;

    internal VideoView(IVideoSource source)
    {
        _source = source;
        Stretch = Stretch.Uniform;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.LowQuality);
        source.FrameAvailable += OnFrame;
        IsVisibleChanged += (_, _) =>
        {
            _wanted = IsVisible;
            OnFrame();
        };
    }

    /// <summary>Pictures shown so far.</summary>
    internal int Shown { get; private set; }

    /// <summary>The largest size with the proportions of the video that fits the area; even numbers, never enlarged.</summary>
    internal static (int Width, int Height) Fit(int videoWidth, int videoHeight, int areaWidth, int areaHeight)
    {
        var scale = Math.Min(1.0, Math.Min((double)Math.Min(areaWidth, LargestWidth) / videoWidth, (double)Math.Min(areaHeight, LargestHeight) / videoHeight));
        return (Math.Max(2, (int)(videoWidth * scale) & ~1), Math.Max(2, (int)(videoHeight * scale) & ~1));
    }

    /// <summary>The space there is, which is not the size of this element: that follows the picture.</summary>
    internal void SetArea(Size area)
    {
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        _areaWidth = Math.Max(2, (int)(area.Width * scale));
        _areaHeight = Math.Max(2, (int)(area.Height * scale));
        OnFrame(); // a paused video would otherwise keep its old size
    }

    internal void Clear()
    {
        _bitmap = null;
        Source = null;
    }

    private void OnFrame()
    {
        // A picture that comes while the last one is still on its way to the screen is skipped.
        if (!_wanted || Interlocked.Exchange(ref _busy, 1) == 1)
        {
            return;
        }

        _ = Task.Run(() =>
        {
            var shown = false;
            try
            {
                var (videoWidth, videoHeight) = _source.VideoSize;
                if (videoWidth <= 0 || videoHeight <= 0)
                {
                    return;
                }

                var (width, height) = Fit(videoWidth, videoHeight, _areaWidth, _areaHeight);
                if (_pixels.Length != width * height * 4)
                {
                    _pixels = new byte[width * height * 4];
                }

                if (_source.CopyFrame(_pixels, width, height))
                {
                    shown = true;
                    Dispatcher.BeginInvoke(DispatcherPriority.Render, () => Show(width, height));
                }
            }
            catch (Exception e)
            {
                Log.Error("video frame", e);
            }
            finally
            {
                if (!shown)
                {
                    Interlocked.Exchange(ref _busy, 0);
                }
            }
        });
    }

    private void Show(int width, int height)
    {
        try
        {
            if (_bitmap is null || _bitmap.PixelWidth != width || _bitmap.PixelHeight != height)
            {
                _bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgr32, null);
                Source = _bitmap;
            }

            _bitmap.WritePixels(new Int32Rect(0, 0, width, height), _pixels, width * 4, 0);
            Shown++;
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
        }
    }
}
