using System.ComponentModel;
using System.Windows;
using WallpaperMatrix.Services;

namespace WallpaperMatrix.Views;

public partial class SettingsWindow
{
    private void OpenUpdates(object sender, RoutedEventArgs e)
    {
        UpdateDraftStatus();
        new UpdateWindow(_hasPendingChanges) { Owner = this }.ShowDialog();
    }
}

public partial class UpdateWindow : Window
{
    private readonly ReleaseUpdate _service = new();
    private readonly bool _draft;
    private ReleaseInfo? _release;
    private CancellationTokenSource? _active;
    private bool _ready, _installing;
    private long _position;

    public UpdateWindow(bool draft)
    {
        InitializeComponent();
        _draft = draft;
        Headline.Text = "Установлена версия " + AppVersion.Current;
        Detail.Text = "Проверка стабильных релизов Gloynus/WallpaperMatrix на GitHub.";
        Next.Content = "Проверить";
        Loaded += (_, _) => NextClick(this, new RoutedEventArgs());
    }

    private async void NextClick(object sender, RoutedEventArgs e)
    {
        if (_active != null || _installing) return;
        Next.Visibility = Visibility.Collapsed;
        CancelAction.Content = "Отмена";
        Bar.IsIndeterminate = true;
        using var cts = new CancellationTokenSource();
        _active = cts;
        try
        {
            if (_ready)
            {
                _installing = true;
                CancelAction.IsEnabled = false;
                Headline.Text = "Подготовка перезапуска";
                await _service.Install();
                ((App)System.Windows.Application.Current).ExitApplication();
                return;
            }
            if (_release == null)
            {
                Headline.Text = "Проверяем GitHub…";
                _release = await _service.Check(cts.Token);
                Headline.Text = _release == null ? "Установлена актуальная версия" : "Доступна версия " + _release.Tag;
                Detail.Text = "Текущая версия " + AppVersion.Current +
                    (_release == null ? "" : $"   ·   {_release.Size / 1048576d:F1} МБ") +
                    (_draft ? "   ·   Сначала примените изменения в панели." : "");
                Next.Content = _release == null ? "Проверить снова" : "Скачать";
                Next.IsEnabled = !_draft || _release == null;
                return;
            }
            Bar.IsIndeterminate = false;
            _position = 0;
            Bar.Maximum = _release.Size;
            PauseAction.Visibility = Visibility.Visible;
            Headline.Text = "Загрузка " + _release.Tag;
            var progress = new Progress<long>(n =>
            {
                if (_active != cts || cts.IsCancellationRequested) return;
                _position = n;
                Bar.Value = n;
                Detail.Text = $"{n/1048576d:F1} из {_release.Size/1048576d:F1} МБ   ·   {n*100d/_release.Size:F0}%";
                if (n == _release.Size && !_service.Paused)
                {
                    Headline.Text = "Проверка SHA-256 и распаковка";
                    PauseAction.Visibility = Visibility.Collapsed;
                }
            });
            await Task.Run(() => _service.Download(_release, progress, cts.Token));
            cts.Token.ThrowIfCancellationRequested();
            _ready = true;
            Headline.Text = "Обновление проверено";
            Detail.Text = "Настройки и плейлисты сохранятся. Программа автоматически запустится после установки.";
            Next.Content = "Установить и перезапустить";
        }
        catch (Exception ex)
        {
            string failure = _installing ? "Не удалось установить обновление" :
                _release == null ? "Не удалось проверить обновления" : "Не удалось скачать обновление";
            if (!cts.IsCancellationRequested) DiagnosticLog.Write(failure, ex);
            _installing = false;
            _service.Resume();
            try { _service.Discard(); } catch (Exception err) { DiagnosticLog.Write("Очистка загрузки.", err); }
            _ready = false;
            _release = null;
            Headline.Text = cts.IsCancellationRequested ? "Отменено" : failure;
            Detail.Text = cts.IsCancellationRequested ? "Установленная версия не изменилась." :
                ex is OperationCanceledException ? "Сервер не ответил вовремя." :
                ex.GetBaseException() is System.Net.Sockets.SocketException
                    { SocketErrorCode: System.Net.Sockets.SocketError.AccessDenied }
                    ? "Windows запретила подключение к GitHub (10013). Проверьте доступ приложения к сети и настройки VPN или прокси."
                    : ex.GetBaseException().Message;
            Next.Content = "Проверить снова";
            PauseAction.Content = "Пауза";
            Bar.Value = 0;
        }
        finally
        {
            _active = null;
            Bar.IsIndeterminate = false;
            CancelAction.IsEnabled = true;
            PauseAction.Visibility = Visibility.Collapsed;
            Next.Visibility = Visibility.Visible;
            CancelAction.Content = _ready ? "Отмена" : "Закрыть";
        }
    }

    private void PauseClick(object sender, RoutedEventArgs e)
    {
        if (_service.Paused) _service.Resume(); else _service.Pause();
        PauseAction.Content = _service.Paused ? "Продолжить" : "Пауза";
        Headline.Text = _service.Paused ? "Загрузка приостановлена" : "Загрузка " + _release?.Tag;
        if (_position == _release?.Size && !_service.Paused) PauseAction.Visibility = Visibility.Collapsed;
    }

    private void CancelClick(object sender, RoutedEventArgs e) => Close();

    private void ClosingUpdate(object? sender, CancelEventArgs e)
    {
        if (_installing) { e.Cancel = true; return; }
        if (_active != null)
        {
            e.Cancel = true;
            CancelAction.IsEnabled = false;
            _active.Cancel();
            return;
        }
        try { _service.Discard(); } catch (Exception ex) { DiagnosticLog.Write("Очистка загрузки.", ex); }
    }
}
