using System.Windows;
using System.Windows.Controls;
using WallpaperMatrix.Models;
using WallpaperMatrix.Services;

namespace WallpaperMatrix.Views;

public partial class SettingsWindow
{
    private int _loadedMode;
    private readonly Dictionary<FrameworkElement, object> _regularHints = [];
    private IEnumerable<(FrameworkElement, string)> ModeHints()
    {
        yield return (ModeHint1, "Плотность задаёт число снежинок в потоке.");
        yield return (ModeHint2, "Вероятность оседания снежинки при попадании в контур образа.");
        yield return (ModeHint3, "Диапазон яркости снежинок. Крупные ближние кристаллы ярче.");
        yield return (ModeHint4, "Доля снежинок с мягким ореолом.");
        yield return (ModeHint5, "Сила ореола снежинок.");
        yield return (ModeHint6, "Скорость падения в долях высоты экрана за секунду.");
        yield return (ModeHint7, "Глубина полёта до таяния. При 100% снег достигает низа экрана.");
        yield return (ModeHint8, "Скорость потускнения осевшего кристалла.");
        yield return (ModeHint9, "Белизна вспышки при касании.");
        yield return (ModeHint10, "Толщина лучей в момент касания.");
        yield return (ModeHint11, "Сила ореола при касании.");
        yield return (ModeHint12, "Время угасания вспышки.");
        yield return (ModeHint13, "Доля снежинок со вспышкой при касании.");
        yield return (ModeHint14, "Верхняя граница размера. Масштаб задаётся относительно кегля.");
        yield return (ModeHint15, "Нижняя граница размера. Ноль соответствует снежной пыли.");
        yield return (ModeHint16, "Максимальная яркость снежинки.");
        yield return (ModeHint17, "Минимальная яркость снежинки.");
        yield return (ModeHint18, "Минимальная глубина полёта до таяния.");
        yield return (ModeHint19, "Максимальная глубина полёта до таяния.");
        yield return (ModeHint20, "Самое медленное потускнение кристалла.");
        yield return (ModeHint21, "Самое быстрое потускнение кристалла.");
    }

    private void ModeChanged(object sender, SelectionChangedEventArgs e)
    {
        int next = VisualSelector.SelectedIndex;
        if (_loading || next < 0 || next == _loadedMode) return;
        _loading = true;
        CommitAllNumericInputs();
        _loading = false;
        if (HasInvalidNumericInput())
        {
            VisualSelector.SelectedIndex = _loadedMode;
            return;
        }
        var draft = ReadSettingsFromControls();
        VisualProfiles.Switch(SelectedMonitorSettings(draft), next);
        SynchronizeLegacySettings(draft);
        LoadSettingsCore(draft, preserveAppliedSettings: true);
        PublishTopologyPreview();
    }

    private void MotifChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading) RefreshTerminalPreview();
    }

    private void UpdateModeLabels()
    {
        if (MotifCombo is null || ImageModeCheck is null) return;
        bool snow = _loadedMode == 2, code = _loadedMode == 0;
        string[] labels = _loadedMode switch
        {
            0 => ["ТЕРМИНАЛ", "СКОРОСТЬ", "ОБЪЁМ", "СИГНАЛ", "ФИЛЬТРАЦИЯ", "ПАМЯТЬ", "ИМПУЛЬС"],
            1 => ["УКРАШЕНИЯ", "СКОРОСТЬ", "ДЛИНА", "СВЕЧЕНИЕ", "ФИЛЬТРАЦИЯ", "ПАМЯТЬ", "ИМПУЛЬС"],
            _ => ["СНЕЖИНКИ", "СКОРОСТЬ", "РАЗМЕР", "СВЕЧЕНИЕ", "ФИЛЬТРАЦИЯ", "ТАЯНИЕ", "ИСКРЕНИЕ"]
        };
        for (int i = 0; i < labels.Length; i++)
            ((ListBoxItem)CurveKindCombo.Items[i]).Content = labels[i];
        BrandTitle.Foreground = (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter()
            .ConvertFromString(((ListBoxItem)VisualSelector.Items[_loadedMode]).Tag.ToString()!)!;
        foreach (var (hint, winter) in ModeHints())
        {
            _regularHints.TryAdd(hint, hint.ToolTip);
            hint.ToolTip = snow ? winter : _regularHints[hint];
        }
        FontCombo.Visibility = ResetFontButton.Visibility = code ? Visibility.Visible : Visibility.Collapsed;
        MotifCombo.Visibility = code ? Visibility.Collapsed : Visibility.Visible;
        MotifTitle.Text = code ? "ШРИФТ" : "НАБОР";
        ((ComboBoxItem)MotifCombo.Items[0]).Content = snow ? "Все кристаллы" : "Все узоры";
        ((ComboBoxItem)MotifCombo.Items[1]).Content = snow ? "Игольчатые" : "Звёзды";
        ((ComboBoxItem)MotifCombo.Items[2]).Content = snow ? "Ветвистые" : "Подвески";
        RevealModes.IsEnabled = ImageModeCheck.IsChecked == true;
    }

    private void ImportLegacy(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Настройки обоев|CurrentSettings.json",
            Title = "Выберите CurrentSettings.json в OperatorData или ChristmasData" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var draft = ReadSettingsFromControls();
            LegacyImport.Merge(draft, dialog.FileName);
            SynchronizeLegacySettings(draft);
            LoadSettingsCore(draft, preserveAppliedSettings: true);
            PublishTopologyPreview();
            StatusText.Text = "ИМПОРТ В ЧЕРНОВИК // ДЛЯ СОХРАНЕНИЯ НАЖМИТЕ ПРИМЕНИТЬ";
        }
        catch (Exception ex) { System.Windows.MessageBox.Show(this, ex.Message, "Импорт"); }
    }
}
