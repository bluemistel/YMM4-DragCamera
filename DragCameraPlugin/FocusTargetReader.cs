using System.Collections;
using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Numerics;
using System.Reflection;
using YukkuriMovieMaker.Commons;
using YukkuriMovieMaker.Plugin.Effects;

namespace DragCameraPlugin;

internal enum FocusStatus
{
    /// <summary>ピントターゲットの位置を読み取れた。</summary>
    Ok,
    /// <summary>再生位置にピントターゲットがない。</summary>
    NoTarget,
    /// <summary>タイムラインを読み取れない。</summary>
    Failed,
}

/// <summary>
/// ピントターゲットが付いたアイテムの位置を、タイムラインから読み取る。
/// Scene.Timeline から先はプラグイン用 API に含まれないため、リフレクションで読み、
/// YMM4 の更新で読めなくなったときは <see cref="FocusStatus.Failed"/> を返す。例外は投げない。
/// </summary>
internal static class FocusTargetReader
{
    static readonly ConcurrentDictionary<(Type Type, string Name, Type ValueType), Delegate?> getters = new();

    /// <param name="scenes">プロジェクトのシーン一覧</param>
    /// <param name="sceneId">描画中のシーン</param>
    /// <param name="frame">タイムライン上の位置</param>
    /// <param name="targets">読み取った位置と強さ（0～1）の追加先</param>
    public static FocusStatus Read(IEnumerable<ISceneInfo> scenes, Guid sceneId, int frame, int fps, List<(Vector3 Position, double Weight)> targets)
    {
        try
        {
            return ReadCore(scenes, sceneId, frame, fps, targets);
        }
        catch (Exception)
        {
            targets.Clear();
            return FocusStatus.Failed;
        }
    }

    static FocusStatus ReadCore(IEnumerable<ISceneInfo> scenes, Guid sceneId, int frame, int fps, List<(Vector3 Position, double Weight)> targets)
    {
        var scene = scenes.First(x => x.ID == sceneId);
        var timeline = Get<object>(scene, "Timeline");
        HashSet<int>? hiddenLayers = null;
        var hasItem = false;
        var hasEffects = false;
        var found = false;

        foreach (var item in Get<IEnumerable>(timeline, "Items"))
        {
            var start = Get<int>(item, "Frame");
            var length = Math.Max(1, Get<int>(item, "Length"));
            if (frame < start || start + length <= frame)
                continue;
            hasItem = true;
            // 音声アイテムのように、映像エフェクトを持たないアイテムもある
            if (!TryGet<IReadOnlyList<IVideoEffect>>(item, "VideoEffects", out var effects))
                continue;
            hasEffects = true;

            FocusTargetEffect? target = null;
            for (var i = 0; i < effects.Count && target is null; i++)
                target = effects[i] is FocusTargetEffect { IsEnabled: true } x ? x : null;
            if (target is null || Get<bool>(item, "IsHidden"))
                continue;
            hiddenLayers ??= GetHiddenLayers(timeline);
            if (hiddenLayers.Contains(Get<int>(item, "Layer")))
                continue;

            float GetPosition(string name) => (float)Get<Animation>(item, name).GetValue(frame - start, length, fps);
            targets.Add((
                new Vector3(GetPosition("X"), GetPosition("Y"), GetPosition("Z")),
                target.Strength.GetValue(frame - start, length, fps) / 100));
            found = true;
        }

        // 描画中ならカメラを付けたアイテムがあるはずなので、映像エフェクトを 1 つも読めないのは異常
        if (hasItem && !hasEffects)
            return FocusStatus.Failed;
        return found ? FocusStatus.Ok : FocusStatus.NoTarget;
    }

    static HashSet<int> GetHiddenLayers(object timeline)
    {
        var layers = new HashSet<int>();
        foreach (var setting in Get<IEnumerable>(Get<object>(timeline, "LayerSettings"), "Items"))
        {
            if (Get<bool>(setting, "IsHidden"))
                layers.Add(Get<int>(setting, "Layer"));
        }
        return layers;
    }

    static T Get<T>(object owner, string name) =>
        TryGet<T>(owner, name, out var value) ? value : throw new MissingMemberException(owner.GetType().FullName, name);

    static bool TryGet<T>(object owner, string name, out T value)
    {
        var getter = (Func<object, T>?)getters.GetOrAdd((owner.GetType(), name, typeof(T)), static key => CreateGetter<T>(key.Type, key.Name));
        value = getter is null ? default! : getter(owner);
        return value is not null && getter is not null;
    }

    /// <summary>毎フレーム読むので、PropertyInfo.GetValue ではなくデリゲートにする。</summary>
    static Func<object, T>? CreateGetter<T>(Type type, string name)
    {
        var property = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
        if (property is not { CanRead: true } || !typeof(T).IsAssignableFrom(property.PropertyType))
            return null;
        var owner = Expression.Parameter(typeof(object));
        var body = Expression.Property(Expression.Convert(owner, type), property);
        return Expression.Lambda<Func<object, T>>(Expression.Convert(body, typeof(T)), owner).Compile();
    }
}
