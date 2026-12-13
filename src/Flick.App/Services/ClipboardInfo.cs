using System.Runtime.InteropServices;
using Flick.Native;

namespace Flick.Services;

internal enum ClipKind { None, Text, Files, Image }

internal readonly record struct ClipInfo(ClipKind Kind, int Count, string Label)
{
    public static readonly ClipInfo Empty = new(ClipKind.None, 0, "—");
}

/// <summary>
/// 只看"复制了什么、多大量"，读完立刻丢弃内容，不落盘、不留痕。
/// 判定顺序：文件 → 文本 → 图片。
/// （Word/Excel 复制文字时剪贴板里同时有位图预览，若先判图片就会误报。）
/// </summary>
internal static class ClipboardInfo
{
    public static async Task<ClipInfo> ReadAsync()
    {
        for (var i = 0; i < 5; i++)
        {
            if (i > 0) await Task.Delay(50).ConfigureAwait(false);
            if (await Task.Run(TryRead).ConfigureAwait(false) is { } info) return info;
        }
        return ClipInfo.Empty;
    }

    // 在同一线程打开和关闭剪贴板。空值表示暂时被占用。
    private static ClipInfo? TryRead()
    {
        if (!NativeMethods.OpenClipboard(IntPtr.Zero)) return null;
        try
        {
            if (NativeMethods.IsClipboardFormatAvailable(NativeMethods.CF_HDROP))
            {
                var h = NativeMethods.GetClipboardData(NativeMethods.CF_HDROP);
                if (h != IntPtr.Zero)
                {
                    var n = (int)NativeMethods.DragQueryFile(h, 0xFFFFFFFF, null, 0);
                    if (n > 0) return new ClipInfo(ClipKind.Files, n, $"{n} 文件");
                }
            }

            if (NativeMethods.IsClipboardFormatAvailable(NativeMethods.CF_UNICODETEXT))
            {
                var h = NativeMethods.GetClipboardData(NativeMethods.CF_UNICODETEXT);
                if (h != IntPtr.Zero)
                {
                    var ptr = NativeMethods.GlobalLock(h);
                    if (ptr != IntPtr.Zero)
                    {
                        try
                        {
                            var s = Marshal.PtrToStringUni(ptr) ?? string.Empty;
                            var n = s.TrimEnd('\0').Length;
                            if (n > 0)
                            {
                                var label = n < 1000
                                    ? $"{n} 字符"
                                    : $"{n / 1000.0:0.#}k 字符";
                                return new ClipInfo(ClipKind.Text, n, label);
                            }
                        }
                        finally { NativeMethods.GlobalUnlock(h); }
                    }
                }
            }

            if (NativeMethods.IsClipboardFormatAvailable(NativeMethods.CF_DIB) ||
                NativeMethods.IsClipboardFormatAvailable(NativeMethods.CF_BITMAP))
            {
                return new ClipInfo(ClipKind.Image, 0, "图片");
            }
        }
        finally
        {
            NativeMethods.CloseClipboard();
        }

        return ClipInfo.Empty;
    }
}
