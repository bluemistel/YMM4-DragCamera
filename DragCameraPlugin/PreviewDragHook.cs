using System.Numerics;
using System.Windows;
using System.Windows.Forms.Integration;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace DragCameraPlugin;

/// <summary>
/// YMM4 本体のプレビュー上の右ドラッグを受け取り、表示中の <see cref="CameraPad"/> に渡す。
/// 本体が使っていない右ボタンのメッセージだけを処理し、左ボタンと中ボタンには触れない。
/// プレビューの構成は公開 API ではないため、見つからない場合は何もしない。
/// </summary>
internal static class PreviewDragHook
{
    const string PreviewViewTypeName = "YukkuriMovieMaker.Views.PreviewView";

    const int WM_KEYDOWN = 0x0100;
    const int WM_KEYUP = 0x0101;
    const int WM_SYSKEYDOWN = 0x0104;
    const int WM_SYSKEYUP = 0x0105;
    const int WM_MOUSEMOVE = 0x0200;
    const int WM_LBUTTONDOWN = 0x0201;
    const int WM_RBUTTONDOWN = 0x0204;
    const int WM_RBUTTONUP = 0x0205;
    const int WM_RBUTTONDBLCLK = 0x0206;
    const int WM_MBUTTONDOWN = 0x0207;
    const int WM_MOUSEWHEEL = 0x020A;
    const int VK_SHIFT = 0x10;
    const int VK_MENU = 0x12;
    const int VK_ESCAPE = 0x1B;
    const int MK_LBUTTON = 0x0001;
    const int MK_RBUTTON = 0x0002;
    const int MK_MBUTTON = 0x0010;

    /// <summary>この距離（px）を超えて動くまではドラッグとして扱わない。</summary>
    const int DragThreshold = 3;

    static readonly List<CameraPad> pads = [];
    static DragContext? drag;
    static bool suppressAltMenu;

    sealed record DragContext(CameraPad Pad, System.Windows.Forms.Control Control, float DipPerPixel, float VideoPixelsPerDip, ModifierKeys Modifiers)
    {
        public (int X, int Y) Last { get; set; }
    }

    public static void Register(CameraPad pad)
    {
        if (pads.Contains(pad))
            return;
        if (pads.Count == 0)
            ComponentDispatcher.ThreadFilterMessage += OnMessage;
        pads.Add(pad);
    }

    public static void Unregister(CameraPad pad)
    {
        if (drag?.Pad == pad)
            Finish(cancel: false);
        if (pads.Remove(pad) && pads.Count == 0)
            ComponentDispatcher.ThreadFilterMessage -= OnMessage;
    }

    /// <summary>Alt を使ったドラッグのあと、Alt を離したときにメニューバーへフォーカスが移らないようにする。</summary>
    public static void SuppressAltMenu() => suppressAltMenu = true;

    static void OnMessage(ref MSG msg, ref bool handled)
    {
        if (handled)
            return;
        if (suppressAltMenu && (int)msg.wParam == VK_MENU)
        {
            if (msg.message is WM_SYSKEYUP or WM_KEYUP)
            {
                suppressAltMenu = false;
                handled = true;
                return;
            }
            // 離したことを受け取れないまま押し直された場合（ビット 30 は押しっぱなしの繰り返し）
            if (msg.message == WM_SYSKEYDOWN && ((long)msg.lParam & (1L << 30)) == 0)
                suppressAltMenu = false;
        }
        // マウスを動かさなくても、Shift を押した時点で 1 軸に固定する
        if (msg.message is WM_KEYDOWN or WM_KEYUP && (int)msg.wParam == VK_SHIFT)
            pads.Find(x => x.IsDragging)?.SetShift(msg.message == WM_KEYDOWN);

        if (drag is null)
        {
            if (msg.message is WM_RBUTTONDOWN or WM_RBUTTONDBLCLK)
                handled = TryStart(msg);
            return;
        }

        switch (msg.message)
        {
            case WM_MOUSEMOVE when msg.hwnd == drag.Control.Handle:
                if (((int)msg.wParam & MK_RBUTTON) == 0)
                    Finish(cancel: false);
                else
                    Move(drag, GetPoint(msg.lParam));
                handled = true;
                break;
            case WM_RBUTTONUP:
                Finish(cancel: false);
                handled = true;
                break;
            case WM_KEYDOWN when (int)msg.wParam == VK_ESCAPE:
                Finish(cancel: true);
                handled = true;
                break;
            // ドラッグ中に本体の移動・拡大が同時に動かないようにする
            case WM_LBUTTONDOWN or WM_MBUTTONDOWN or WM_MOUSEWHEEL or WM_RBUTTONDOWN or WM_RBUTTONDBLCLK:
                handled = true;
                break;
        }
    }

    static bool TryStart(in MSG msg)
    {
        // 本体が左ドラッグや中ドラッグを処理している間は開始しない
        if (((int)msg.wParam & (MK_LBUTTON | MK_MBUTTON)) != 0)
            return false;
        if (System.Windows.Forms.Control.FromHandle(msg.hwnd) is not { } control)
            return false;
        if (pads.LastOrDefault(x => x.CanDrag && !x.IsDragging) is not { } pad)
            return false;
        if (FindPreview(control) is not var (host, view))
            return false;

        var dipPerPixel = control.Width > 0 && host.ActualWidth > 0 ? (float)(host.ActualWidth / control.Width) : 1f;
        drag = new(pad, control, dipPerPixel, GetVideoPixelsPerDip(view), Keyboard.Modifiers) { Last = GetPoint(msg.lParam) };
        control.Capture = true;
        control.MouseCaptureChanged += OnCaptureChanged;
        return true;
    }

    static void Move(DragContext context, (int X, int Y) point)
    {
        var dx = point.X - context.Last.X;
        var dy = point.Y - context.Last.Y;
        if (!context.Pad.IsDragging)
        {
            if (Math.Abs(dx) < DragThreshold && Math.Abs(dy) < DragThreshold)
                return;
            if (!context.Pad.StartDrag(context.Modifiers))
            {
                Finish(cancel: false);
                return;
            }
        }
        context.Last = point;
        var dip = new Vector2(dx, dy) * context.DipPerPixel;
        context.Pad.Drag(dip, dip * context.VideoPixelsPerDip);
    }

    static void Finish(bool cancel)
    {
        if (drag is not { } context)
            return;
        drag = null;
        context.Control.MouseCaptureChanged -= OnCaptureChanged;
        context.Control.Capture = false;
        if (cancel)
            context.Pad.CancelDrag();
        else
            context.Pad.EndDrag();
    }

    static void OnCaptureChanged(object? sender, EventArgs e)
    {
        if (drag is { Control.Capture: false })
            Finish(cancel: false);
    }

    static (WindowsFormsHost Host, FrameworkElement View)? FindPreview(System.Windows.Forms.Control control)
    {
        if (Application.Current is not { } app)
            return null;
        foreach (Window window in app.Windows)
        {
            if (Find(window, null) is { } found)
                return found;
        }
        return null;

        (WindowsFormsHost, FrameworkElement)? Find(DependencyObject node, FrameworkElement? view)
        {
            if (node is FrameworkElement element && element.GetType().FullName == PreviewViewTypeName)
                view = element;
            if (node is WindowsFormsHost host)
                return view is not null && ReferenceEquals(host.Child, control) ? (host, view) : null;
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            {
                if (Find(VisualTreeHelper.GetChild(node, i), view) is { } found)
                    return found;
            }
            return null;
        }
    }

    /// <summary>プレビューの表示倍率から、1 DIP が動画の何 px に当たるかを求める。</summary>
    static float GetVideoPixelsPerDip(FrameworkElement view)
    {
        var percent = view.DataContext?.GetType().GetProperty("PreviewZoomPercent")?.GetValue(view.DataContext);
        return percent is double value and > 0 ? (float)(100.0 / value) : 1f;
    }

    static (int X, int Y) GetPoint(IntPtr lParam)
    {
        var value = (long)lParam;
        return ((short)(value & 0xFFFF), (short)((value >> 16) & 0xFFFF));
    }
}
