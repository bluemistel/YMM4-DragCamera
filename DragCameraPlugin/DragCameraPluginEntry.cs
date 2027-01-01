using YukkuriMovieMaker.Plugin;
using YukkuriMovieMaker.Plugin.Update;

namespace DragCameraPlugin;

/// <summary>プラグインの一覧とプラグインポータルに出す情報。</summary>
public class DragCameraPluginEntry : IPlugin
{
    public string Name => "ドラッグカメラプラグイン";

    public PluginDetailsAttribute? Details { get; } = new() { AuthorName = "あおもや" };

    // プラグインポータルのアップデート確認。GitHub の Releases のタグ（v0.6.0 など）と、csproj の Version を比べる。
    // 生成しただけでは通信しない。Updater は YMM4 の Beta 版の API なので、CS0618 の警告を止める
#pragma warning disable CS0618
    public IPluginUpdater? Updater { get; } = new GitHubReleasesPluginUpdater<DragCameraPluginEntry>("bluemistel", "YMM4-DragCamera");
#pragma warning restore CS0618
}
