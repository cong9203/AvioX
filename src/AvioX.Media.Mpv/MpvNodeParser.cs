using System.Runtime.InteropServices;
using AvioX.Core.Models;
using AvioX.Media.Mpv.Interop;

namespace AvioX.Media.Mpv;

internal static unsafe class MpvNodeParser
{
    public static IReadOnlyList<MediaTrack> ParseTracks(nint nodePtr)
    {
        if (nodePtr == nint.Zero)
        {
            return Array.Empty<MediaTrack>();
        }

        MpvNode root = *(MpvNode*)nodePtr;
        if (root.Format != MpvFormat.NodeArray || root.List == nint.Zero)
        {
            return Array.Empty<MediaTrack>();
        }

        MpvNodeList list = *(MpvNodeList*)root.List;
        if (list.Num <= 0 || list.Values == nint.Zero)
        {
            return Array.Empty<MediaTrack>();
        }

        List<MediaTrack> tracks = new(list.Num);
        MpvNode* items = (MpvNode*)list.Values;

        for (int i = 0; i < list.Num; i++)
        {
            if (items[i].Format != MpvFormat.NodeMap || items[i].List == nint.Zero)
            {
                continue;
            }

            MediaTrack? track = ParseTrackMap(*(MpvNodeList*)items[i].List);
            if (track is not null)
            {
                tracks.Add(track);
            }
        }

        return tracks;
    }

    public static IReadOnlyList<ChapterInfo> ParseChapters(nint nodePtr)
    {
        if (nodePtr == nint.Zero)
        {
            return Array.Empty<ChapterInfo>();
        }

        MpvNode root = *(MpvNode*)nodePtr;
        if (root.Format != MpvFormat.NodeArray || root.List == nint.Zero)
        {
            return Array.Empty<ChapterInfo>();
        }

        MpvNodeList list = *(MpvNodeList*)root.List;
        if (list.Num <= 0 || list.Values == nint.Zero)
        {
            return Array.Empty<ChapterInfo>();
        }

        List<(string Title, TimeSpan Start)> raw = new(list.Num);
        MpvNode* items = (MpvNode*)list.Values;

        for (int i = 0; i < list.Num; i++)
        {
            if (items[i].Format != MpvFormat.NodeMap || items[i].List == nint.Zero)
            {
                continue;
            }

            MpvNodeList map = *(MpvNodeList*)items[i].List;
            string? title = null;
            double timeSeconds = 0;

            ReadMap(map, (key, value) =>
            {
                if (string.Equals(key, "title", StringComparison.Ordinal) && value.Format == MpvFormat.String)
                {
                    title = Marshal.PtrToStringUTF8(value.String);
                }
                else if (string.Equals(key, "time", StringComparison.Ordinal))
                {
                    if (value.Format == MpvFormat.Double)
                    {
                        timeSeconds = value.Double;
                    }
                    else if (value.Format == MpvFormat.Int64)
                    {
                        timeSeconds = value.Int64;
                    }
                }
            });

            if (double.IsNaN(timeSeconds) || double.IsInfinity(timeSeconds) || timeSeconds < 0)
            {
                timeSeconds = 0;
            }

            string resolvedTitle = string.IsNullOrWhiteSpace(title)
                ? $"Chapter {raw.Count + 1}"
                : title.Trim();

            raw.Add((resolvedTitle, TimeSpan.FromSeconds(timeSeconds)));
        }

        List<ChapterInfo> chapters = new(raw.Count);
        for (int i = 0; i < raw.Count; i++)
        {
            TimeSpan? endTime = i + 1 < raw.Count ? raw[i + 1].Start : null;
            chapters.Add(new ChapterInfo(i, raw[i].Title, raw[i].Start, endTime));
        }

        return chapters;
    }

    private static MediaTrack? ParseTrackMap(MpvNodeList map)
    {
        int id = 0;
        TrackType? type = null;
        string? title = null;
        string? language = null;
        string? codec = null;
        bool isDefault = false;
        bool isExternal = false;
        bool isSelected = false;
        int? mainSelection = null;

        ReadMap(map, (key, value) =>
        {
            switch (key)
            {
                case "id" when value.Format == MpvFormat.Int64:
                    id = (int)value.Int64;
                    break;
                case "type" when value.Format == MpvFormat.String:
                    string? rawType = Marshal.PtrToStringUTF8(value.String);
                    type = rawType switch
                    {
                        "video" => TrackType.Video,
                        "audio" => TrackType.Audio,
                        "sub" => TrackType.Subtitle,
                        _ => null
                    };
                    break;
                case "title" when value.Format == MpvFormat.String:
                    title = Marshal.PtrToStringUTF8(value.String);
                    break;
                case "lang" when value.Format == MpvFormat.String:
                    language = Marshal.PtrToStringUTF8(value.String);
                    break;
                case "codec" when value.Format == MpvFormat.String:
                    codec = Marshal.PtrToStringUTF8(value.String);
                    break;
                case "default" when value.Format == MpvFormat.Flag:
                    isDefault = value.Flag != 0;
                    break;
                case "external" when value.Format == MpvFormat.Flag:
                    isExternal = value.Flag != 0;
                    break;
                case "selected" when value.Format == MpvFormat.Flag:
                    isSelected = value.Flag != 0;
                    break;
                case "main-selection" when value.Format == MpvFormat.Int64:
                    mainSelection = (int)value.Int64;
                    break;
            }
        });

        if (id <= 0 || type is null)
        {
            return null;
        }

        bool isPrimarySelected = type == TrackType.Subtitle
            ? isSelected && (mainSelection is null or 0)
            : isSelected;
        bool isSecondarySelected = type == TrackType.Subtitle && isSelected && mainSelection == 1;

        return new MediaTrack(
            Id: id,
            Type: type.Value,
            Title: string.IsNullOrWhiteSpace(title) ? null : title.Trim(),
            Language: string.IsNullOrWhiteSpace(language) ? null : language.Trim(),
            Codec: string.IsNullOrWhiteSpace(codec) ? null : codec.Trim(),
            IsDefault: isDefault,
            IsExternal: isExternal,
            IsSelected: isPrimarySelected,
            IsSecondarySelected: isSecondarySelected);
    }

    private static void ReadMap(MpvNodeList map, Action<string, MpvNode> visitor)
    {
        if (map.Num <= 0 || map.Values == nint.Zero || map.Keys == nint.Zero)
        {
            return;
        }

        MpvNode* values = (MpvNode*)map.Values;
        nint* keys = (nint*)map.Keys;

        for (int i = 0; i < map.Num; i++)
        {
            if (keys[i] == nint.Zero)
            {
                continue;
            }

            string? key = Marshal.PtrToStringUTF8(keys[i]);
            if (key is not null)
            {
                visitor(key, values[i]);
            }
        }
    }
}
