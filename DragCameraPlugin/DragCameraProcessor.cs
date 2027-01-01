using System.Numerics;
using Vortice.Direct2D1;
using Vortice.Direct2D1.Effects;
using YukkuriMovieMaker.Commons;
using YukkuriMovieMaker.Player.Video;

namespace DragCameraPlugin;

internal sealed class DragCameraProcessor : IVideoEffectProcessor
{
    /// <summary>Direct2D のガウスぼかしに指定できる上限。</summary>
    const double MaxDeviation = 250;

    readonly DragCameraEffect item;
    readonly GaussianBlur blur;
    readonly List<(Vector3 Position, double Weight)> focusTargets = [];

    public ID2D1Image Output { get; }

    public DragCameraProcessor(IGraphicsDevicesAndContext devices, DragCameraEffect item)
    {
        this.item = item;
        blur = new GaussianBlur(devices.DeviceContext)
        {
            StandardDeviation = 0,
            BorderMode = BorderMode.Hard,
            Optimization = GaussianBlurOptimization.Quality,
        };
        Output = blur.Output;
    }

    public void SetInput(ID2D1Image? input) => blur.SetInput(0, input, true);

    public void ClearInput() => blur.SetInput(0, null, true);

    public DrawDescription Update(EffectDescription desc)
    {
        var frame = desc.ItemPosition.Frame;
        var length = desc.ItemDuration.Frame;
        var fps = desc.FPS;
        var draw = desc.DrawDescription;
        var state = item.GetState(frame, length, fps);

        var amount = state.GetBlur(
            Vector3.Transform(draw.Draw, draw.Camera),
            item.Blur.GetValue(frame, length, fps),
            GetFocusPosition(desc, state),
            item.FocusRange.GetValue(frame, length, fps));
        // ぼかしたあとで拡大されるので、拡大率の分だけ小さくする
        var zoom = Math.Max(Math.Abs(draw.Zoom.X), Math.Abs(draw.Zoom.Y));
        var deviation = zoom > 0 ? Math.Min(amount / zoom, MaxDeviation) : 0;
        blur.StandardDeviation = deviation < 0.1 ? 0 : (float)deviation;
        blur.BorderMode = item.IsFixedSize ? BorderMode.Hard : BorderMode.Soft;

        return draw with
        {
            Camera = draw.Camera * state.CreateMatrix(),
            PerspectiveDistance = state.EyeDistance,
            FovMode = CameraFovMode.Perspective,
        };
    }

    double GetFocusPosition(EffectDescription desc, CameraState state)
    {
        var manual = item.FocusPosition.GetValue(desc.ItemPosition.Frame, desc.ItemDuration.Frame, desc.FPS);
        if (!item.IsAutoFocus)
            return manual;
        focusTargets.Clear();
        var status = FocusTargetReader.Read(desc.Scenes, desc.SceneId, desc.TimelinePosition.Frame, desc.FPS, focusTargets);
        if (desc.Usage != TimelineSourceUsage.Exporting)
            item.SetFocusStatus(status);
        return state.GetAutoFocusPosition(focusTargets, manual);
    }

    public void Dispose()
    {
        Output.Dispose();
        blur.SetInput(0, null, true);
        blur.Dispose();
    }
}
