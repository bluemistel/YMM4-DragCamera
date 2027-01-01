using YukkuriMovieMaker.Commons;
using YukkuriMovieMaker.Controls;

namespace DragCameraPlugin;

/// <summary>
/// 操作パッドの「動きの種類」で選べる種類。
/// 緩急の「補間」と「時間制御」は、中間点の位置で中間点の値にならず、ドラッグした構図が反映されないので含めない。
/// </summary>
internal static class MotionTypes
{
    /// <summary>緩急6 / Expo / 減速。YMM4 の登場・退場エフェクトの初期値と同じ。</summary>
    public const AnimationType Default = AnimationType.Expo_Out;

    public static IReadOnlyList<AnimationType> Basics { get; } =
        [AnimationType.直線移動, AnimationType.加減速移動, AnimationType.瞬間移動, AnimationType.補間移動];

    /// <summary>各グループの先頭（加速）。続く 3 つが減速・加減速・減加速。並びは YMM4 のメニューと同じ。</summary>
    public static IReadOnlyList<AnimationType> Easings { get; } =
        [AnimationType.Sine_In, AnimationType.Quad_In, AnimationType.Cubic_In, AnimationType.Quart_In, AnimationType.Quint_In, AnimationType.Expo_In];

    public static IReadOnlyList<AnimationType> SpecialEasings { get; } =
        [AnimationType.Circ_In, AnimationType.Back_In, AnimationType.Elastic_In, AnimationType.Bounce_In];

    public static IEnumerable<AnimationType> GetModes(AnimationType first) =>
        Enumerable.Range((int)first, 4).Select(x => (AnimationType)x);

    public static bool IsSelectable(AnimationType type) =>
        Basics.Contains(type) || Easings.Concat(SpecialEasings).SelectMany(GetModes).Contains(type);

    /// <summary>「緩急1 / Sine / 加速」のような、YMM4 と同じ表示名。</summary>
    public static string GetName(AnimationType type) => AnimationTypeToToolTipConverter.ConvertText(type, ignoreModes: false);

    /// <summary>「緩急1 / Sine」のような、グループの表示名。</summary>
    public static string GetGroupName(AnimationType type) => AnimationTypeToToolTipConverter.ConvertText(type, ignoreModes: true);

    /// <summary>「加速」のような、グループ内での表示名。</summary>
    public static string GetModeName(AnimationType type) => GetName(type).Split(" / ")[^1];
}
