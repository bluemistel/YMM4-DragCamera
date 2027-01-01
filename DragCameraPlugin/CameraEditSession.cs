using System.Numerics;
using YukkuriMovieMaker.Commons;

namespace DragCameraPlugin;

internal enum CameraDragMode { Orbit, Pan, Dolly, Roll }

/// <summary>
/// 1 回のドラッグの間の編集。
/// 中間点の自動追加がオンのときは、値が変わった項目だけを再生位置の中間点に書き込む。
/// オフのときは、再生位置に最も近い点の値を書き換える。
/// </summary>
internal sealed class CameraEditSession
{
    const double Epsilon = 1e-9;
    /// <summary>これより小さい変化は計算誤差とみなし、動きを付けない。</summary>
    const double MinChange = 1e-4;
    /// <summary>斜めに動かしたときに固定する軸が頻繁に入れ替わらないよう、入れ替えに必要な移動量の比。</summary>
    const float AxisSwitchRate = 1.2f;

    readonly Track[] tracks;
    readonly CameraState start;
    readonly KeyFrames? keyFrames;
    readonly int frame;
    readonly int length;
    readonly bool autoKeyFrame;
    readonly AnimationType motionType;
    CameraState current;
    bool isKeyFrameInserted;
    Vector2 totalDip;
    Vector2 totalVideoPixels;
    bool isSelectingAxis;
    bool isAxisKeyDown;

    public CameraDragMode Mode { get; }

    /// <summary>固定している軸。true = 横、false = 縦、null = 固定していない。</summary>
    public bool? LockedHorizontal { get; private set; }

    public CameraEditSession(DragCameraEffect effect, int frame, int length, int fps, CameraDragMode mode = CameraDragMode.Orbit)
    {
        Mode = mode;
        this.frame = frame;
        this.length = length;
        keyFrames = effect.X.KeyFrames;
        autoKeyFrame = effect.IsAutoKeyFrame && keyFrames is not null;
        motionType = effect.MotionType;
        start = current = effect.GetState(frame, length, fps);
        tracks =
        [
            new(effect.X, s => s.X),
            new(effect.Y, s => s.Y),
            new(effect.Z, s => s.Z),
            new(effect.Distance, s => s.Distance),
            new(effect.RotationY, s => s.RotationY),
            new(effect.RotationX, s => s.RotationX),
            new(effect.RotationZ, s => s.RotationZ),
            new(effect.Fov, s => s.Fov),
            new(effect.Perspective, s => s.Perspective),
        ];
    }

    /// <param name="dip">マウスの移動量（DIP）</param>
    /// <param name="videoPixels">動画の解像度でのマウスの移動量</param>
    public void Drag(Vector2 dip, Vector2 videoPixels)
    {
        totalDip += dip;
        totalVideoPixels += videoPixels;
        SelectAxis();
        if (LockedHorizontal is { } isHorizontal)
        {
            current = Mode == CameraDragMode.Pan
                ? start.PanAxis(totalVideoPixels, isHorizontal)
                : start.OrbitAxis(totalDip, isHorizontal);
            Apply();
            return;
        }
        current = Mode switch
        {
            CameraDragMode.Pan => current.Pan(videoPixels),
            CameraDragMode.Dolly => current.Dolly(dip),
            CameraDragMode.Roll => current.Roll(dip),
            _ => current.Orbit(dip),
        };
        Apply();
    }

    /// <summary>
    /// 1 軸に固定する。<see cref="EndAxisSelection"/> を呼ぶまでは、ドラッグの開始から大きく動いたほうの軸に切り替わる。
    /// 固定はドラッグが終わるまで続く。前後の移動と傾きは 1 つの項目しか動かないので対象にしない。
    /// </summary>
    public void BeginAxisSelection()
    {
        if (Mode is not (CameraDragMode.Orbit or CameraDragMode.Pan))
            return;
        isSelectingAxis = isAxisKeyDown = true;
        Drag(Vector2.Zero, Vector2.Zero);
    }

    public void EndAxisSelection()
    {
        isAxisKeyDown = false;
        // まだ動いていないときは、動き始めた方向で決める
        if (LockedHorizontal is not null)
            isSelectingAxis = false;
    }

    void SelectAxis()
    {
        if (!isSelectingAxis)
            return;
        var move = Vector2.Abs(start.RemoveRoll(totalDip));
        if (move == Vector2.Zero)
            return;
        LockedHorizontal = LockedHorizontal switch
        {
            true => move.Y <= move.X * AxisSwitchRate,
            false => move.X > move.Y * AxisSwitchRate,
            null => move.X >= move.Y,
        };
        isSelectingAxis = isAxisKeyDown;
    }

    void Apply()
    {
        foreach (var track in tracks)
        {
            var delta = track.Select(current) - track.Select(start);
            if (Math.Abs(delta) < MinChange)
            {
                // 固定する前に動かした軸に、値の変わらない動きを残さない
                if (LockedHorizontal is not null)
                    track.Restore();
                if (!track.IsActive)
                    continue;
            }
            Activate(track);
            track.Write(track.StartValue + delta);
        }
    }

    public void Cancel()
    {
        foreach (var track in tracks)
            track.Restore();
        if (isKeyFrameInserted)
            keyFrames!.Remove(frame);
        isKeyFrameInserted = false;
    }

    /// <summary>書き込み先の点を決める。必要なら中間点を追加し、動きのない項目に動きの種類を割り当てる。</summary>
    void Activate(Track track)
    {
        if (track.IsActive)
            return;

        var animation = track.Animation;
        if (!autoKeyFrame || !CanUseKeyFrame(animation.AnimationType))
        {
            track.Activate(GetNearestKeyIndex(animation, frame, length), 0);
            return;
        }
        if (frame <= 0)
        {
            track.Activate(0, animation.AnimationType == AnimationType.なし ? 0 : CountHold(animation, 0, 0));
            return;
        }

        if (!keyFrames!.Frames.Contains(frame))
        {
            keyFrames.Insert(frame);
            isKeyFrameInserted = true;
        }
        if (animation.AnimationType == AnimationType.なし)
            track.ChangeType(motionType);

        var index = keyFrames.Frames.IndexOf(frame) + 1;
        // 追加した点の値は補間の種類によって前後の点からずれるので、1 つ前の点と比べる
        track.Activate(index, CountHold(animation, isKeyFrameInserted ? index - 1 : index, index));
    }

    /// <summary>
    /// <paramref name="from"/> 以降の点の値がすべて同じなら、<paramref name="index"/> より後の点の数を返す。
    /// 後に動きがないときは、書き換えた値を最後まで保つため。
    /// </summary>
    static int CountHold(Animation animation, int from, int index)
    {
        // 値の数が中間点の数とずれている場合は、先にそろえる
        animation.BeginEdit();
        animation.EndEditAsync();

        var values = animation.Values;
        for (var i = from + 1; i < values.Count; i++)
        {
            if (i != index && Math.Abs(values[i].Value - values[from].Value) >= Epsilon)
                return 0;
        }
        return Math.Max(0, values.Count - 1 - index);
    }

    static bool CanUseKeyFrame(AnimationType type) => type == AnimationType.なし || type.IsKeyFrameSupported();

    internal static int GetNearestKeyIndex(Animation animation, int frame, int length)
    {
        var type = animation.AnimationType;
        // 「移動量指定」の 2 番目は値ではなく移動量なので、常に開始値を書き換える
        if (type is AnimationType.なし or AnimationType.移動量指定)
            return 0;
        var frames = type.IsKeyFrameSupported() && animation.KeyFrames is { } keyFrames ? keyFrames.Frames : [];
        return FindNearestKey(frames, frame, length);
    }

    /// <summary>0 = 開始点、1～n = 中間点、n+1 = 終了点。</summary>
    internal static int FindNearestKey(IReadOnlyList<int> frames, int frame, int length)
    {
        var best = 0;
        var bestDistance = Math.Abs(frame);
        for (var i = 1; i <= frames.Count + 1; i++)
        {
            var position = i <= frames.Count ? frames[i - 1] : length;
            var distance = Math.Abs(frame - position);
            if (distance < bestDistance)
                (best, bestDistance) = (i, distance);
        }
        return best;
    }

    /// <summary>1 つの項目の書き込み先と、取り消すための元の値。</summary>
    sealed class Track(Animation animation, Func<CameraState, double> select)
    {
        (AnimationValue Value, double Original)[]? targets;
        AnimationType? originalType;

        public Animation Animation => animation;
        public Func<CameraState, double> Select => select;
        public bool IsActive => targets is not null;
        public double StartValue => targets![0].Original;

        public void Activate(int index, int holdCount)
        {
            animation.BeginEdit();
            animation.EndEditAsync();
            index = Math.Clamp(index, 0, animation.Values.Count - 1);
            targets = [.. animation.Values.Skip(index).Take(holdCount + 1).Select(x => (x, x.Value))];
        }

        public void ChangeType(AnimationType type)
        {
            originalType = animation.AnimationType;
            SetType(type);
        }

        public void Write(double value)
        {
            value = Math.Clamp(value, animation.MinValue, animation.MaxValue);
            foreach (var (target, _) in targets!)
                target.Value = value;
        }

        public void Restore()
        {
            if (targets is null)
                return;
            foreach (var (target, original) in targets)
                target.Value = original;
            if (originalType is { } type)
                SetType(type);
            targets = null;
            originalType = null;
        }

        void SetType(AnimationType type)
        {
            animation.BeginEdit();
            animation.AnimationType = type;
            animation.EndEditAsync();
            // 編集の終了時に本体が種類の変更を検出すると値を作り直すので、変更済みとして記録し直す
            animation.BeginEdit();
        }
    }
}
