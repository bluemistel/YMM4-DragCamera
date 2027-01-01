using System.Numerics;

namespace DragCameraPlugin;

/// <summary>
/// ある時点のカメラの値と、マウス操作による値の変化を計算する。YMM4 に依存しない。
/// 座標系は YMM4 と同じ（右が +X、下が +Y、手前が +Z）。
/// 行列の組み立ては YMM4 標準の「カメラ回り込み」と同じ。
/// </summary>
public readonly record struct CameraState(
    double X, double Y, double Z, double Distance,
    double RotationY, double RotationX, double RotationZ,
    double Fov, double Perspective)
{
    public const double DefaultDistance = 1000;
    /// <summary>YMM4 標準の投影（焦点距離 1000px）を高さ 1080px の画角で表した値。</summary>
    public const double DefaultFov = 56.7380926;
    public const double MinDistance = 1;
    public const double MaxDistance = 100000;

    const double OrbitDegreesPerDip = 0.3;
    const double DollyRatePerDip = 0.005;
    const double RollDegreesPerDip = 0.3;
    /// <summary>縦の平行移動で Y だけを動かす角度の範囲（垂直回転 70° まで）。</summary>
    const double MinVerticalPanCos = 0.342;
    /// <summary>オートフォーカスのピント位置を、カメラまでの距離のどこまで近づけるか。</summary>
    const double MaxFocusRate = 0.9;

    public static CameraState Default { get; } =
        new(0, 0, 0, DefaultDistance, 0, 0, 0, DefaultFov, 100);

    /// <summary>画角から求めた焦点距離。解像度で既定の見え方が変わらないよう、高さは 1080px 固定で計算する。</summary>
    public double FocalLength => 540.0 / Math.Tan(Math.Clamp(Fov, 1, 170) * Math.PI / 360.0);

    /// <summary>
    /// 遠近感による倍率。焦点距離とカメラの距離に同じ倍率を掛けるので、注視点での大きさは変わらない。
    /// </summary>
    double PerspectiveScale => 100.0 / Math.Clamp(Perspective, 1, 1000);

    /// <summary>YMM4 に渡す視点距離。</summary>
    public float EyeDistance => (float)(FocalLength * PerspectiveScale);

    Matrix4x4 CreateRotation() =>
        Matrix4x4.CreateRotationY(ToRadian(-RotationY)) *
        Matrix4x4.CreateRotationX(ToRadian(-RotationX)) *
        Matrix4x4.CreateRotationZ(ToRadian(RotationZ));

    public Matrix4x4 CreateMatrix()
    {
        var distance = Math.Max(Distance, MinDistance) * PerspectiveScale;
        return Matrix4x4.CreateTranslation((float)-X, (float)-Y, (float)-Z) *
            CreateRotation() *
            Matrix4x4.CreateTranslation(0, 0, (float)(EyeDistance - distance));
    }

    /// <summary>注視点を中心に回り込む。手前側の面がマウスと同じ向きに動く。</summary>
    public CameraState Orbit(Vector2 dip)
    {
        // 画面が傾いているときも見た目の上下左右で回るように、傾きの分だけ戻す
        var move = RemoveRoll(dip);
        return this with
        {
            RotationY = RotationY - move.X * OrbitDegreesPerDip,
            RotationX = RotationX + move.Y * OrbitDegreesPerDip,
        };
    }

    /// <summary>画面の傾きを除いた、カメラにとっての横と縦の移動量を求める。</summary>
    public Vector2 RemoveRoll(Vector2 move) => Vector2.Transform(move, Matrix3x2.CreateRotation(-ToRadian(RotationZ)));

    /// <summary>水平回転だけ、または垂直回転だけを動かす。</summary>
    public CameraState OrbitAxis(Vector2 dip, bool isHorizontal)
    {
        var state = Orbit(dip);
        return isHorizontal ? this with { RotationY = state.RotationY } : this with { RotationX = state.RotationX };
    }

    /// <summary>
    /// 横だけ、または縦だけに平行移動する。横では Y が変わらず、縦では Y だけが変わる。
    /// 真上や真下に近い角度では、Y を動かしても画面上で縦に動かないので、画面の縦方向に動かす。
    /// </summary>
    public CameraState PanAxis(Vector2 videoPixels, bool isHorizontal)
    {
        var move = RemoveRoll(videoPixels);
        var cos = Math.Cos(ToRadian(RotationX));
        if (!isHorizontal && Math.Abs(cos) >= MinVerticalPanCos)
            return this with { Y = Y - move.Y * Math.Max(Distance, MinDistance) / FocalLength / cos };

        var axisMove = isHorizontal ? new Vector2(move.X, 0) : new Vector2(0, move.Y);
        var state = Pan(Vector2.Transform(axisMove, Matrix3x2.CreateRotation(ToRadian(RotationZ))));
        return isHorizontal ? state with { Y = Y } : state;
    }

    /// <summary>平行移動する。注視点の位置にあるものがマウスと同じ量だけ画面上を動く。</summary>
    /// <param name="videoPixels">動画の解像度でのマウスの移動量</param>
    public CameraState Pan(Vector2 videoPixels)
    {
        var scale = (float)(Math.Max(Distance, MinDistance) / FocalLength);
        var world = Vector3.TransformNormal(
            new Vector3(videoPixels * scale, 0),
            Matrix4x4.Transpose(CreateRotation()));
        return this with { X = X - world.X, Y = Y - world.Y, Z = Z - world.Z };
    }

    /// <summary>前後に移動する。上へのドラッグで近づく。</summary>
    public CameraState Dolly(Vector2 dip) => this with
    {
        Distance = Math.Clamp(
            Math.Max(Distance, MinDistance) * Math.Exp(dip.Y * DollyRatePerDip),
            MinDistance, MaxDistance),
    };

    /// <summary>画面を傾ける。右へのドラッグで時計回りに傾く。</summary>
    public CameraState Roll(Vector2 dip) => this with { RotationZ = RotationZ + dip.X * RollDegreesPerDip };

    /// <summary>
    /// ピントのずれによるぼかしの大きさ（空間上の px）を求める。
    /// レンズのボケと同じく、ピントの合う面からの奥行きの差に比例し、カメラが近いほど大きい。
    /// 遠近感は見え方だけを変える値なので、ぼかしには影響しない。
    /// </summary>
    /// <param name="point">アイテムの位置</param>
    /// <param name="strength">奥行きの差がカメラとの距離と等しいときのぼかしの大きさ</param>
    /// <param name="focusPosition">ピントの合う面の、注視点からのずれ（手前が +）</param>
    /// <param name="focusRange">ぼかさない奥行きの幅</param>
    public double GetBlur(Vector3 point, double strength, double focusPosition, double focusRange)
    {
        var offset = Math.Max(0, Math.Abs(GetDepth(point) - focusPosition) - focusRange / 2);
        var focusDistance = Math.Max(Distance - focusPosition, MinDistance);
        return strength * offset / focusDistance;
    }

    /// <summary>注視点から見た奥行き（手前が +）。</summary>
    double GetDepth(Vector3 point) =>
        Vector3.Transform(point - new Vector3((float)X, (float)Y, (float)Z), CreateRotation()).Z;

    /// <summary>
    /// 強さで重み付けしたターゲットの奥行きから、ピント位置を求める。
    /// 強さの合計が 1 に満たない分は手動の値と混ぜるので、強さを 0 まで変えてもピントが飛ばない。
    /// </summary>
    /// <param name="targets">ターゲットの位置と強さ（0～1）</param>
    /// <param name="manualPosition">手動のピント位置</param>
    public double GetAutoFocusPosition(IReadOnlyList<(Vector3 Position, double Weight)> targets, double manualPosition)
    {
        double sum = 0, total = 0;
        foreach (var (position, weight) in targets)
        {
            // カメラのすぐ前や後ろにピントを合わせると、全体が極端にぼけるため制限する
            sum += Math.Min(GetDepth(position), Math.Max(Distance, MinDistance) * MaxFocusRate) * weight;
            total += weight;
        }
        return (sum + manualPosition * Math.Max(0, 1 - total)) / Math.Max(1, total);
    }

    static float ToRadian(double degree) => (float)(degree * Math.PI / 180.0);
}
