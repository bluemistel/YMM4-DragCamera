using System.Windows;
using System.Windows.Controls;
using YukkuriMovieMaker.Commons;

namespace DragCameraPlugin;

/// <summary>オートフォーカスの状態と、手動の値に切り替わっているときの理由を表示する。</summary>
internal sealed class FocusStatusEditorAttribute : PropertyEditorAttribute2
{
    public FocusStatusEditorAttribute()
    {
        PropertyEditorSize = PropertyEditorSize.FullWidth;
        IsMultiEditing = false;
    }

    public override FrameworkElement Create() => new FocusStatusText();

    public override void SetBindings(FrameworkElement control, ItemProperty[] itemProperties)
    {
        if (control is FocusStatusText text && itemProperties.Length > 0)
            text.SetTarget(itemProperties[0].PropertyOwner as DragCameraEffect);
    }

    public override void ClearBindings(FrameworkElement control)
    {
        if (control is FocusStatusText text)
            text.SetTarget(null);
    }
}

internal sealed class FocusStatusText : TextBlock
{
    DragCameraEffect? effect;

    public FocusStatusText()
    {
        TextWrapping = TextWrapping.Wrap;
        Margin = new Thickness(0, 2, 0, 2);
        SetResourceReference(ForegroundProperty, SystemColors.ControlTextBrushKey);
        Loaded += (_, _) => Subscribe();
        Unloaded += (_, _) => Unsubscribe();
        UpdateText();
    }

    internal void SetTarget(DragCameraEffect? effect)
    {
        Unsubscribe();
        this.effect = effect;
        if (IsLoaded)
            Subscribe();
        UpdateText();
    }

    void Subscribe()
    {
        Unsubscribe();
        if (effect is not null)
            effect.FocusStatusChanged += OnFocusStatusChanged;
        UpdateText();
    }

    void Unsubscribe()
    {
        if (effect is not null)
            effect.FocusStatusChanged -= OnFocusStatusChanged;
    }

    // 描画スレッドから呼ばれる
    void OnFocusStatusChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(UpdateText);

    void UpdateText()
    {
        Text = effect?.FocusStatus switch
        {
            FocusStatus.NoTarget => "ピントターゲットがないため「ピント位置」を使用中",
            FocusStatus.Failed => "ターゲットの位置を取得できないため「ピント位置」を使用中",
            _ => "ピントターゲットに合わせています",
        };
    }
}
