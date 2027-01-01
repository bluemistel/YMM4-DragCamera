using System.ComponentModel.DataAnnotations;
using Vortice.Direct2D1;
using YukkuriMovieMaker.Commons;
using YukkuriMovieMaker.Controls;
using YukkuriMovieMaker.Exo;
using YukkuriMovieMaker.Player.Video;
using YukkuriMovieMaker.Plugin;
using YukkuriMovieMaker.Plugin.Effects;

namespace DragCameraPlugin;

/// <summary>
/// ドラッグカメラのオートフォーカスでピントを合わせるアイテムに付ける目印。映像は変えない。
/// 位置は <see cref="FocusTargetReader"/> がタイムラインから読み取る。
/// </summary>
[VideoEffect("ピントターゲット", ["カメラ"], ["カメラ", "camera", "ピント", "オートフォーカス", "AF", "ぼかし", "被写界深度"], IsAviUtlSupported = false)]
[PluginDetails(AuthorName = "あおもや")]
public class FocusTargetEffect : VideoEffectBase
{
    public override string Label => "ピントターゲット";

    [Display(GroupName = "ピントターゲット", Name = "強さ", Description = "ピントを合わせる強さ。複数のアイテムで増減させると、ピントが滑らかに移る", Order = 0)]
    [AnimationSlider("F0", "%", 0, 100)]
    public Animation Strength { get; } = new(100, 0, 100);

    public override IEnumerable<string> CreateExoVideoFilters(int keyFrameIndex, ExoOutputDescription exoOutputDescription) => [];

    public override IVideoEffectProcessor CreateVideoEffect(IGraphicsDevicesAndContext devices) => new FocusTargetProcessor();

    protected override IEnumerable<IAnimatable> GetAnimatables() => [Strength];

    /// <summary>入力をそのまま出力する。</summary>
    sealed class FocusTargetProcessor : IVideoEffectProcessor
    {
        ID2D1Image? input;

        public ID2D1Image Output => input!;

        public void SetInput(ID2D1Image? input) => this.input = input;

        public void ClearInput() => input = null;

        public DrawDescription Update(EffectDescription desc) => desc.DrawDescription;

        public void Dispose()
        {
        }
    }
}
