using System.ComponentModel;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using YukkuriMovieMaker.Commons;

namespace DragCameraPlugin;

/// <summary>
/// 設定欄の操作パッド。表示されている間だけ、プレビューの右ドラッグを受け付ける。
/// </summary>
public partial class CameraPad : UserControl, IPropertyEditorControl2
{
    /// <summary>パッド上の移動量 1 DIP を、動画の何 px の移動として扱うか。</summary>
    const float PadPixelsPerDip = 2f;

    DragCameraEffect? effect;
    IEditorInfo? info;
    CameraEditSession? session;
    Point lastPoint;
    bool isShiftDown;

    public event EventHandler? BeginEdit;
    public event EventHandler? EndEdit;

    public CameraPad()
    {
        InitializeComponent();
        MotionTypeButton.ContextMenu = CreateMotionTypeMenu();
        Loaded += (_, _) => PreviewDragHook.Register(this);
        Unloaded += (_, _) =>
        {
            PreviewDragHook.Unregister(this);
            EndDrag();
        };
        PadArea.MouseDown += PadArea_MouseDown;
        PadArea.MouseMove += PadArea_MouseMove;
        PadArea.MouseUp += (_, _) => PadArea.ReleaseMouseCapture();
        PadArea.LostMouseCapture += (_, _) => EndDrag();
    }

    internal void SetTarget(DragCameraEffect? effect)
    {
        if (!ReferenceEquals(this.effect, effect))
            EndDrag();
        if (this.effect is not null)
            PropertyChangedEventManager.RemoveHandler(this.effect, OnMotionTypeChanged, nameof(DragCameraEffect.MotionType));
        this.effect = effect;
        if (effect is not null)
            PropertyChangedEventManager.AddHandler(effect, OnMotionTypeChanged, nameof(DragCameraEffect.MotionType));
        DataContext = effect;
        UpdateMotionTypeText();
        UpdateTargetText();
    }

    public void SetEditorInfo(IEditorInfo? info)
    {
        if (this.info?.KeyFrames is { } oldKeyFrames)
            PropertyChangedEventManager.RemoveHandler(oldKeyFrames, OnKeyFramesChanged, "");
        this.info = info;
        if (info?.KeyFrames is { } keyFrames)
            PropertyChangedEventManager.AddHandler(keyFrames, OnKeyFramesChanged, "");
        UpdateTargetText();
    }

    /// <summary>
    /// 再生位置がアイテムの範囲内にあるときだけ編集できる。
    /// ロック中も編集できる（グループ制御をロックして、左ドラッグでの移動だけを防げるようにするため）。
    /// </summary>
    internal bool CanDrag
    {
        get
        {
            if (effect is not { IsEnabled: true } || info is null || !IsEnabled)
                return false;
            var frame = info.ItemPosition.Frame;
            return 0 <= frame && frame < info.ItemDuration.Frame;
        }
    }

    internal bool IsDragging => session is not null;

    /// <param name="modifiers">マウスのボタンを押したときの修飾キー。操作の種類を決める</param>
    internal bool StartDrag(ModifierKeys modifiers)
    {
        if (session is not null || !CanDrag)
            return false;
        BeginEdit?.Invoke(this, EventArgs.Empty);
        session = new(effect!, info!.ItemPosition.Frame, info.ItemDuration.Frame, info.VideoInfo.FPS, GetMode(modifiers));
        isShiftDown = modifiers.HasFlag(ModifierKeys.Shift);
        return true;
    }

    internal void Drag(Vector2 dip, Vector2 videoPixels)
    {
        if (session is null)
            return;
        if (session.Mode == CameraDragMode.Roll)
            PreviewDragHook.SuppressAltMenu();
        SetShift(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
        session.Drag(dip, videoPixels);
        UpdateLockText();
    }

    /// <summary>ドラッグ中に Shift が押されたら 1 軸に固定する。平行移動では、いったん離してから押し直したときに固定する。</summary>
    internal void SetShift(bool isDown)
    {
        if (session is null || isShiftDown == isDown)
            return;
        isShiftDown = isDown;
        if (isDown)
            session.BeginAxisSelection();
        else
            session.EndAxisSelection();
        UpdateLockText();
    }

    internal void CancelDrag()
    {
        session?.Cancel();
        EndDrag();
    }

    internal void EndDrag()
    {
        if (session is null)
            return;
        session = null;
        EndEdit?.Invoke(this, EventArgs.Empty);
        UpdateTargetText();
    }

    static CameraDragMode GetMode(ModifierKeys modifiers)
    {
        if (modifiers.HasFlag(ModifierKeys.Shift))
            return CameraDragMode.Pan;
        if (modifiers.HasFlag(ModifierKeys.Control))
            return CameraDragMode.Dolly;
        return modifiers.HasFlag(ModifierKeys.Alt) ? CameraDragMode.Roll : CameraDragMode.Orbit;
    }

    void PadArea_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton is not (MouseButton.Left or MouseButton.Right) || !StartDrag(Keyboard.Modifiers))
            return;
        lastPoint = e.GetPosition(this);
        PadArea.CaptureMouse();
        e.Handled = true;
    }

    void PadArea_MouseMove(object sender, MouseEventArgs e)
    {
        if (!PadArea.IsMouseCaptured)
            return;
        var point = e.GetPosition(this);
        var dip = new Vector2((float)(point.X - lastPoint.X), (float)(point.Y - lastPoint.Y));
        lastPoint = point;
        Drag(dip, dip * PadPixelsPerDip);
    }

    void ResetButton_Click(object sender, RoutedEventArgs e) => Edit(x => x.ResetCamera());

    void AutoKeyFrameCheckBox_Click(object sender, RoutedEventArgs e) =>
        Edit(x => x.IsAutoKeyFrame = !x.IsAutoKeyFrame);

    void SharedMotionTypeCheckBox_Click(object sender, RoutedEventArgs e) =>
        Edit(x => x.IsMotionTypeShared = !x.IsMotionTypeShared);

    ContextMenu CreateMotionTypeMenu()
    {
        var items = new List<(MenuItem Item, AnimationType[] Types)>();
        var menu = new ContextMenu();
        foreach (var type in MotionTypes.Basics)
            menu.Items.Add(CreateItem(type, MotionTypes.GetName(type)));
        foreach (var groups in new[] { MotionTypes.Easings, MotionTypes.SpecialEasings })
        {
            menu.Items.Add(new Separator());
            foreach (var first in groups)
            {
                var group = new MenuItem { Header = MotionTypes.GetGroupName(first) };
                var modes = MotionTypes.GetModes(first).ToArray();
                foreach (var type in modes)
                    group.Items.Add(CreateItem(type, MotionTypes.GetModeName(type)));
                items.Add((group, modes));
                menu.Items.Add(group);
            }
        }
        menu.Opened += (_, _) =>
        {
            foreach (var (item, types) in items)
                item.IsChecked = effect is not null && types.Contains(effect.MotionType);
        };
        return menu;

        MenuItem CreateItem(AnimationType type, string header)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => Edit(x => x.SelectMotionType(type));
            items.Add((item, [type]));
            return item;
        }
    }

    /// <summary>ドラッグ以外の変更を、元に戻す操作 1 回分として記録する。</summary>
    void Edit(Action<DragCameraEffect> action)
    {
        if (effect is null || session is not null)
            return;
        BeginEdit?.Invoke(this, EventArgs.Empty);
        action(effect);
        EndEdit?.Invoke(this, EventArgs.Empty);
        UpdateTargetText();
    }

    void OnMotionTypeChanged(object? sender, PropertyChangedEventArgs e) => UpdateMotionTypeText();

    void UpdateMotionTypeText() =>
        MotionTypeText.Text = effect is null ? "" : MotionTypes.GetName(effect.MotionType);

    void OnKeyFramesChanged(object? sender, PropertyChangedEventArgs e) => UpdateTargetText();

    void UpdateLockText()
    {
        if (session?.LockedHorizontal is { } isHorizontal)
            TargetText.Text = "固定：" + (session.Mode, isHorizontal) switch
            {
                (CameraDragMode.Pan, true) => "横方向",
                (CameraDragMode.Pan, false) => "縦方向",
                (_, true) => "水平回転",
                _ => "垂直回転",
            };
    }

    void UpdateTargetText()
    {
        TargetText.Text = "";
        if (effect is null || info is null)
            return;
        var length = info.ItemDuration.Frame;
        var frame = info.ItemPosition.Frame;
        // 動きが設定されている項目があるときだけ、書き換える点を表示する
        var animated = new[] { effect.X, effect.Y, effect.Z, effect.Distance, effect.RotationY, effect.RotationX, effect.RotationZ }
            .FirstOrDefault(x => x.AnimationType is not (AnimationType.なし or AnimationType.移動量指定));

        if (effect.IsAutoKeyFrame && effect.X.KeyFrames is { } keyFrames)
        {
            if (frame <= 0)
                TargetText.Text = animated is null ? "" : "編集する点：開始点";
            else if (keyFrames.Frames.IndexOf(frame) is >= 0 and var i)
                TargetText.Text = $"編集する点：中間点 {i + 1}";
            else
                TargetText.Text = "編集する点：新しい中間点";
            return;
        }

        if (animated is null)
            return;
        var index = CameraEditSession.GetNearestKeyIndex(animated, frame, length);
        var last = animated.AnimationType.IsKeyFrameSupported() ? (animated.KeyFrames?.Count ?? 0) + 1 : 1;
        TargetText.Text = "編集する点：" + (index == 0 ? "開始点" : index == last ? "終了点" : $"中間点 {index}");
    }
}
