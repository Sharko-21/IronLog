using System.Windows.Controls;
using System.Windows.Threading;
using IronLog.Core;
using static IronLog.Desktop.Ui;

namespace IronLog.Desktop;

public partial class MainWindow
{
    GitHubBackup? backupConfig;
    DispatcherTimer? backupTimer;
    CancellationTokenSource? activeUpload;
    string backupStatus = "";
    TextBlock? backupLabel;

    void SetBackupStatus(string message)
    {
        backupStatus = message;
        if (backupLabel != null) backupLabel.Text = message;
    }

    void StopGitHubBackup()
    {
        backupTimer?.Stop();
        backupTimer = null;
        activeUpload?.Cancel();
        activeUpload = null;
        backupConfig = null;
        backupLabel = null;
        backupStatus = "";
    }

    void StartGitHubBackup()
    {
        try { backupConfig = GitHubBackup.Load(store); }
        catch (Exception ex)
        {
            SetBackupStatus("Ошибка настроек GitHub. " + ex.Message);
            return;
        }
        if (backupConfig == null) return;
        backupTimer = new DispatcherTimer();
        backupTimer.Tick += async (_, _) => await UploadBackup();
        ScheduleBackup();
    }

    void ScheduleBackup()
    {
        backupTimer!.Stop();
        if (backupConfig!.Minutes == 0)
        {
            activeUpload?.Cancel();
            SetBackupStatus("Автоматическая отправка отключена.");
            return;
        }
        backupTimer.Interval = TimeSpan.FromMinutes(backupConfig.Minutes);
        backupTimer.Start();
        _ = UploadBackup();
    }

    async Task UploadBackup()
    {
        if (activeUpload != null || backupConfig == null) return;
        var profile = store;
        var config = backupConfig;
        using var upload = new CancellationTokenSource();
        activeUpload = upload;
        SetBackupStatus("Проверяем копию на GitHub…");
        try
        {
            bool changed = await Task.Run(() => config.SyncAsync(profile, upload.Token));
            if (activeUpload == upload && !upload.IsCancellationRequested)
                SetBackupStatus($"{DateTime.Now:dd.MM HH:mm} · " + (changed ? "Копия обновлена" : "Копия актуальна"));
        }
        catch (Exception ex)
        {
            if (activeUpload == upload && !upload.IsCancellationRequested)
                SetBackupStatus("Сбой синхронизации. " + ex.Message);
        }
        finally
        {
            if (activeUpload == upload) activeUpload = null;
        }
    }

    void AddGitHubSettings(StackPanel storage)
    {
        if (backupConfig == null && backupStatus.Length == 0) return;
        var panel = Stack(SectionTitle("Копия на GitHub"));
        if (backupConfig != null)
        {
            panel.Children.Add(Text($"{backupConfig.Owner}/{backupConfig.Repository}", 14, "Muted"));
            var interval = Box(backupConfig.Minutes.ToString());
            Field(panel, "Интервал в минутах · 0 отключает автоотправку", interval);
            panel.Children.Add(Bar(Act("Применить", () => Done(() =>
            {
                if (!int.TryParse(interval.Text, out int minutes) || minutes is < 0 or > 1440)
                    throw new InvalidDataException("Введите целое число от 0 до 1440.");
                var updated = backupConfig with { Minutes = minutes };
                updated.Save(store);
                backupConfig = updated;
                ScheduleBackup();
            })), Button("Синхронизировать", () => _ = UploadBackup())));
        }
        backupLabel = Text(backupStatus, 13, "Muted");
        panel.Children.Add(backupLabel);
        var card = Card(panel);
        card.Margin = new(0,12,0,0);
        storage.Children.Add(card);
    }
}
