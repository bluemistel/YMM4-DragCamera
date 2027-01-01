using System.ComponentModel.DataAnnotations;
using YukkuriMovieMaker.Commons;
using YukkuriMovieMaker.Controls;
using YukkuriMovieMaker.Exo;
using YukkuriMovieMaker.ItemEditor.CustomVisibilityAttributes;
using YukkuriMovieMaker.Player.Video;
using YukkuriMovieMaker.Plugin;
using YukkuriMovieMaker.Plugin.Effects;

namespace DragCameraPlugin;

/// <summary>
/// 注視点を中心に動くカメラ。グループ制御に追加して使う。
/// </summary>
[VideoEffect("ドラッグカメラ", ["カメラ"], ["カメラ", "camera", "3D", "視野角", "遠近感", "ぼかし", "ピント", "被写界深度", "オートフォーカス"], IsAviUtlSupported = false)]
[PluginDetails(AuthorName = "あおもや")]
public class DragCameraEffect : VideoEffectBase
{
    const string Group = "ドラッグカメラ";
    const string FocusGroup = "ピント";

    public override string Label => "ドラッグカメラ";

    /// <summary>操作パッドを表示するためのプロパティ。値は持たない。</summary>
    [Display(GroupName = Group, Name = "", Order = 0)]
    [CameraPadEditor]
    public bool Pad => false;

    /// <summary>ドラッグした位置に中間点を自動で追加するか。操作パッドのチェックボックスで切り替える。</summary>
    public bool IsAutoKeyFrame { get => isAutoKeyFrame; set => Set(ref isAutoKeyFrame, value); }
    bool isAutoKeyFrame = true;

    /// <summary>ドラッグで新しく動きが付く項目に使う種類。操作パッドの「動きの種類」で選ぶ。</summary>
    public AnimationType MotionType
    {
        get => motionType;
        set => Set(ref motionType, MotionTypes.IsSelectable(value) ? value : MotionTypes.Default);
    }
    AnimationType motionType = MotionTypes.Default;

    /// <summary>「動きの種類」を選んだときに、動きのある項目すべてを同じ種類に変えるか。</summary>
    public bool IsMotionTypeShared { get => isMotionTypeShared; set => Set(ref isMotionTypeShared, value); }
    bool isMotionTypeShared = true;

    [Display(GroupName = Group, Name = "X", Description = "カメラが向く位置（横）", Order = 10)]
    [AnimationSlider("F1", "px", -500, 500)]
    public Animation X { get; } = new(0, -100000, 100000);

    [Display(GroupName = Group, Name = "Y", Description = "カメラが向く位置（縦）", Order = 11)]
    [AnimationSlider("F1", "px", -500, 500)]
    public Animation Y { get; } = new(0, -100000, 100000);

    [Display(GroupName = Group, Name = "Z", Description = "カメラが向く位置（奥行き）", Order = 12)]
    [AnimationSlider("F1", "px", -500, 500)]
    public Animation Z { get; } = new(0, -100000, 100000);

    [Display(GroupName = Group, Name = "距離", Description = "カメラが向く位置からカメラまでの距離", Order = 13)]
    [AnimationSlider("F1", "px", 100, 3000)]
    public Animation Distance { get; } = new(CameraState.DefaultDistance, CameraState.MinDistance, CameraState.MaxDistance);

    [Display(GroupName = Group, Name = "水平回転", Description = "カメラを左右に回り込ませる角度", Order = 14)]
    [AnimationSlider("F1", "°", -180, 180)]
    public Animation RotationY { get; } = new(0, -100000, 100000);

    [Display(GroupName = Group, Name = "垂直回転", Description = "カメラを上下に回り込ませる角度", Order = 15)]
    [AnimationSlider("F1", "°", -90, 90)]
    public Animation RotationX { get; } = new(0, -100000, 100000);

    [Display(GroupName = Group, Name = "傾き", Description = "画面の傾き", Order = 16)]
    [AnimationSlider("F1", "°", -180, 180)]
    public Animation RotationZ { get; } = new(0, -100000, 100000);

    [Display(GroupName = Group, Name = "視野角", Description = "小さいほど拡大し、大きいほど広い範囲が映る", Order = 17)]
    [AnimationSlider("F1", "°", 10, 120)]
    public Animation Fov { get; } = new(CameraState.DefaultFov, 1, 170);

    [Display(GroupName = Group, Name = "遠近感", Description = "カメラが向く位置の大きさを変えずに、手前と奥の大きさの差を変える", Order = 18)]
    [AnimationSlider("F0", "%", 10, 300)]
    public Animation Perspective { get; } = new(100, 1, 1000);

    [Display(GroupName = FocusGroup, Name = "ぼかし", Description = "ピントが合っていないアイテムのぼかしの強さ", Order = 30)]
    [AnimationSlider("F1", "px", 0, 100)]
    public Animation Blur { get; } = new(0, 0, 1000);

    [Display(GroupName = FocusGroup, Name = "オートフォーカス", Description = "「ピントターゲット」を追加したアイテムにピントを合わせる", Order = 31)]
    [ToggleSlider]
    public bool IsAutoFocus { get => isAutoFocus; set => Set(ref isAutoFocus, value); }
    bool isAutoFocus;

    /// <summary>オートフォーカスの状態を表示するためのプロパティ。値は持たない。</summary>
    [Display(GroupName = FocusGroup, Name = "", Order = 32)]
    [FocusStatusEditor]
    [ShowPropertyEditorWhen(nameof(IsAutoFocus), true)]
    public bool FocusStatusView => false;

    [Display(GroupName = FocusGroup, Name = "ピント位置", Description = "0 でカメラが向く位置にピントが合う。大きくすると手前、小さくすると奥に合う。オートフォーカス中は、ピントターゲットがないときに使う", Order = 33)]
    [AnimationSlider("F1", "px", -1000, 1000)]
    public Animation FocusPosition { get; } = new(0, -100000, 100000);

    [Display(GroupName = FocusGroup, Name = "ピント範囲", Description = "ピント位置を中心に、ぼかさない奥行きの幅", Order = 34)]
    [AnimationSlider("F1", "px", 0, 1000)]
    public Animation FocusRange { get; } = new(0, 0, 100000);

    [Display(GroupName = FocusGroup, Name = "サイズ固定", Description = "画像の端を透けさせずにぼかす", Order = 35)]
    [ToggleSlider]
    public bool IsFixedSize { get => isFixedSize; set => Set(ref isFixedSize, value); }
    bool isFixedSize = true;

    /// <summary>カメラの構図を決める項目。ピントの項目は含まない。</summary>
    Animation[] CameraAnimations => [X, Y, Z, Distance, RotationY, RotationX, RotationZ, Fov, Perspective];

    /// <summary>直前の描画でのオートフォーカスの状態。保存しない。</summary>
    internal FocusStatus FocusStatus { get; private set; }
    internal event EventHandler? FocusStatusChanged;

    internal void SetFocusStatus(FocusStatus status)
    {
        if (FocusStatus == status)
            return;
        FocusStatus = status;
        FocusStatusChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// 動きの種類を選ぶ。一括で割り当てる設定なら、動きのあるカメラの項目もすべて同じ種類に変える。
    /// 中間点を使わない種類（移動量指定・ランダム移動・反復移動）の項目は、値の意味が変わるので変えない。
    /// </summary>
    internal void SelectMotionType(AnimationType type)
    {
        MotionType = type;
        if (!IsMotionTypeShared)
            return;
        foreach (var animation in CameraAnimations)
        {
            if (animation.AnimationType.IsKeyFrameSupported())
                animation.AnimationType = MotionType;
        }
    }

    /// <summary>
    /// カメラの項目を、動きのない初期値に戻す。
    /// 中間点はグループ制御のほかの項目と共有しているので、追加も削除もしない。
    /// </summary>
    internal void ResetCamera()
    {
        foreach (var animation in CameraAnimations)
        {
            animation.AnimationType = AnimationType.なし;
            animation.SetFirstValue(animation.DefaultValue);
        }
    }

    internal CameraState GetState(long frame, long length, int fps) => new(
        X.GetValue(frame, length, fps),
        Y.GetValue(frame, length, fps),
        Z.GetValue(frame, length, fps),
        Distance.GetValue(frame, length, fps),
        RotationY.GetValue(frame, length, fps),
        RotationX.GetValue(frame, length, fps),
        RotationZ.GetValue(frame, length, fps),
        Fov.GetValue(frame, length, fps),
        Perspective.GetValue(frame, length, fps));

    public override IEnumerable<string> CreateExoVideoFilters(int keyFrameIndex, ExoOutputDescription exoOutputDescription) => [];

    public override IVideoEffectProcessor CreateVideoEffect(IGraphicsDevicesAndContext devices) => new DragCameraProcessor(devices, this);

    protected override IEnumerable<IAnimatable> GetAnimatables() =>
        [.. CameraAnimations, Blur, FocusPosition, FocusRange];
}
