using System.Globalization;
using System.Runtime.InteropServices;

namespace EveryPlayer.Core;

/// <summary>
/// Reads the sound of a file without playing it, through the filters of the FFmpeg that comes with the player. All the
/// decoding is done by its "amovie" source, so nothing here depends on FFmpeg's inner structures except the first
/// fields of a frame, which have kept their places for many years.
/// </summary>
internal static unsafe partial class AudioReader
{
    public const int Rate = 8000; // enough to tell sound from silence
    public const int Channels = 2;

    private const int SearchChildren = 1;
    private const int SampleCountOffset = 112; // AVFrame: 8 data pointers, 8 line sizes, extended_data, width, height

    /// <summary>
    /// Hands over blocks of interleaved stereo samples from <paramref name="from"/> on until the end of the file, or
    /// until <paramref name="onBlock"/> returns false. False when the file cannot be read.
    /// </summary>
    /// <param name="filters">What the sound goes through on the way, in FFmpeg's notation.</param>
    public static bool Read(string file, TimeSpan from, Func<ReadOnlySpan<float>, bool> onBlock, string filters = "", int rate = Rate)
    {
        var graph = avfilter_graph_alloc();
        var frame = av_frame_alloc();
        try
        {
            var source = avfilter_graph_alloc_filter(graph, avfilter_get_by_name("amovie"), "in");
            if (source == 0 || av_opt_set(source, "filename", file, SearchChildren) < 0
                || av_opt_set(source, "seek_point", from.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture), SearchChildren) < 0
                || avfilter_init_str(source, null) < 0)
            {
                return false;
            }

            var last = source;
            var chain = filters.Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Append($"aformat=sample_fmts=flt:channel_layouts=stereo:sample_rates={rate}").Append("abuffersink");
            var number = 0;
            foreach (var step in chain)
            {
                var parts = step.Split('=', 2);
                if (avfilter_graph_create_filter(out var next, avfilter_get_by_name(parts[0]), $"f{number++}", parts.ElementAtOrDefault(1), 0, graph) < 0
                    || avfilter_link(last, 0, next, 0) < 0)
                {
                    return false;
                }

                last = next;
            }

            if (avfilter_graph_config(graph, 0) < 0)
            {
                return false;
            }

            while (av_buffersink_get_frame(last, frame) >= 0)
            {
                var samples = *(float**)frame;
                var count = *(int*)(frame + SampleCountOffset);
                var goOn = onBlock(new ReadOnlySpan<float>(samples, count * Channels));
                av_frame_unref(frame);
                if (!goOn)
                {
                    break;
                }
            }

            return true;
        }
        finally
        {
            av_frame_free(ref frame);
            avfilter_graph_free(ref graph);
        }
    }

    [LibraryImport("avfilter-11")]
    private static partial nint avfilter_graph_alloc();

    [LibraryImport("avfilter-11")]
    private static partial void avfilter_graph_free(ref nint graph);

    [LibraryImport("avfilter-11", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint avfilter_get_by_name(string name);

    [LibraryImport("avfilter-11", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint avfilter_graph_alloc_filter(nint graph, nint filter, string name);

    [LibraryImport("avfilter-11", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int avfilter_graph_create_filter(out nint context, nint filter, string name, string? args, nint opaque, nint graph);

    [LibraryImport("avfilter-11", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int avfilter_init_str(nint context, string? args);

    [LibraryImport("avfilter-11")]
    private static partial int avfilter_link(nint source, uint sourcePad, nint target, uint targetPad);

    [LibraryImport("avfilter-11")]
    private static partial int avfilter_graph_config(nint graph, nint log);

    [LibraryImport("avfilter-11")]
    private static partial int av_buffersink_get_frame(nint sink, nint frame);

    [LibraryImport("avutil-60", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int av_opt_set(nint target, string name, string value, int flags);

    [LibraryImport("avutil-60")]
    private static partial nint av_frame_alloc();

    [LibraryImport("avutil-60")]
    private static partial void av_frame_unref(nint frame);

    [LibraryImport("avutil-60")]
    private static partial void av_frame_free(ref nint frame);
}
