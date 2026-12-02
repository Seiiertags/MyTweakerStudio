using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using WinTweakStudio.Models;
using WinTweakStudio.Services;

namespace WinTweakStudio.Views;

public partial class PluginInstallWindow : Window
{
    private readonly AppState _state;
    private readonly string _filePath;
    private readonly MtpVerificationResult _verification;
    public MtpInstallResult? InstallResult { get; private set; }

    public PluginInstallWindow(AppState state, string filePath)
    {
        InitializeComponent();
        _state = state;
        _filePath = filePath;
        _verification = PluginSystemService.VerifyFile(filePath);
        BindUi();
    }

    private void BindUi()
    {
        DialogTitleText.Text = Loc.T("Install Plugin (.mtp)", "Установка плагина (.mtp)");
        DescriptionHeadingText.Text = Loc.T("Description", "Описание");
        ChangelogHeadingText.Text = Loc.T("Release notes / Fixes", "Список изменений / исправлений");
        PayloadHeadingText.Text = Loc.T("Included components", "Содержимое плагина");
        CancelBtn.Content = Loc.T("Cancel", "Отмена");

        var pkg = _verification.Package;
        RootBorder.Background = MakeOpaqueBrush("BgBrush", "#FF10141F");
        var cardOpaque = MakeOpaqueBrush("CardBrush", "#FF171C2B");
        InfoCardBorder.Background = cardOpaque;
        PayloadCardBorder.Background = cardOpaque;

        if (pkg is not null)
        {
            PluginNameText.Text = string.IsNullOrWhiteSpace(pkg.Name) ? Path.GetFileNameWithoutExtension(_filePath) : pkg.Name;
            VersionBadgeText.Text = $"v{pkg.Version}";
            AuthorMetaText.Text = Loc.T($"Author: {pkg.Author}", $"Автор: {pkg.Author}");
            DescriptionBodyText.Text = string.IsNullOrWhiteSpace(pkg.Description)
                ? Loc.T("No description provided.", "Описание не указано.")
                : pkg.Description;
            ChangelogBodyText.Text = string.IsNullOrWhiteSpace(pkg.Changelog)
                ? Loc.T("No release notes.", "Примечания к выпуску не указаны.")
                : pkg.Changelog;
            PayloadSummaryText.Text = BuildPayloadSummary(pkg);
        }
        else
        {
            PluginNameText.Text = Path.GetFileName(_filePath);
            VersionBadgeText.Text = "ERROR";
            AuthorMetaText.Text = _filePath;
            DescriptionBodyText.Text = _verification.Details;
            ChangelogBodyText.Text = "—";
            PayloadSummaryText.Text = "—";
        }

        ApplyVerificationBanner(_verification);
    }

    private void ApplyVerificationBanner(MtpVerificationResult v)
    {
        SigHeadlineText.Text = v.Headline;
        SigDetailText.Text = v.Details;
        SigFingerprintText.Text = string.IsNullOrWhiteSpace(v.SignerFingerprint)
            ? Loc.T($"Official key fingerprint: {v.OfficialFingerprint}", $"Отпечаток официального ключа: {v.OfficialFingerprint}")
            : Loc.T(
                $"Signer key: {v.SignerFingerprint}  |  Official app key: {v.OfficialFingerprint}",
                $"Ключ подписи: {v.SignerFingerprint}  |  Официальный ключ программы: {v.OfficialFingerprint}");

        switch (v.Status)
        {
            case MtpSignatureStatus.OfficialAuthor:
                var authorLabel = string.IsNullOrWhiteSpace(v.Package?.Author) ? "Seiiertags" : v.Package!.Author;
                OfficialAuthorBadge.Visibility = Visibility.Visible;
                OfficialAuthorBadgeText.Text = $"✓ {authorLabel}";
                SigHeadlineText.Text = Loc.T(
                    $"✓ Official verified signature: {authorLabel}",
                    $"✓ Официальная подпись {authorLabel} подтверждена");
                SigBannerBorder.Background = MakeOpaqueBlend("#122B24", "#122B24");
                SigBannerBorder.BorderBrush = TryBrush("SuccessBrush", "#5CDAA9");
                SigHeadlineText.Foreground = TryBrush("SuccessBrush", "#5CDAA9");
                InstallBtn.Content = Loc.T("✓ Install Official Plugin", "✓ Установить официальный плагин");
                InstallBtn.IsEnabled = true;
                StatusFooterText.Text = Loc.T("Ready to install verified package.", "Готово к установке проверенного плагина.");
                break;

            case MtpSignatureStatus.ThirdPartyValid:
                OfficialAuthorBadge.Visibility = Visibility.Collapsed;
                SigHeadlineText.Text = "⚠ " + v.Headline;
                if (v.Package?.Author?.Contains("Seiiertags", StringComparison.OrdinalIgnoreCase) == true)
                {
                    SigHeadlineText.Text = Loc.T(
                        "⚠ Impersonation warning: signature is NOT from official Seiiertags key",
                        "⚠ Осторожно: подпись НЕ принадлежит официальному ключу Seiiertags");
                }
                SigBannerBorder.Background = MakeOpaqueBlend("#2C2214", "#2A2115");
                SigBannerBorder.BorderBrush = TryBrush("WarningBrush", "#F7C065");
                SigHeadlineText.Foreground = TryBrush("WarningBrush", "#F7C065");
                InstallBtn.Content = Loc.T("⚠ Install Third-Party Plugin", "⚠ Установить сторонний плагин");
                InstallBtn.IsEnabled = true;
                StatusFooterText.Text = Loc.T("Verify you trust this author before installing.", "Убедитесь, что доверяете автору перед установкой.");
                break;

            case MtpSignatureStatus.UpdateRequired:
                OfficialAuthorBadge.Visibility = v.IsOfficialAuthor ? Visibility.Visible : Visibility.Collapsed;
                if (v.IsOfficialAuthor && !string.IsNullOrWhiteSpace(v.Package?.Author))
                    OfficialAuthorBadgeText.Text = $"✓ {v.Package.Author}";
                SigHeadlineText.Text = "⬆ " + v.Headline;
                SigBannerBorder.Background = MakeOpaqueBlend("#2C2214", "#2A2115");
                SigBannerBorder.BorderBrush = TryBrush("WarningBrush", "#F7C065");
                SigHeadlineText.Foreground = TryBrush("WarningBrush", "#F7C065");
                InstallBtn.Content = Loc.T(
                    $"⬆ Update to {v.Package?.MinAppVersion ?? "1.3.2"}+",
                    $"⬆ Обновитесь до {v.Package?.MinAppVersion ?? "1.3.2"}+");
                InstallBtn.IsEnabled = false;
                StatusFooterText.Text = Loc.T(
                    "Please download the latest MyTweakerStudio release first.",
                    "Скачайте актуальную версию MyTweakerStudio для установки.");
                break;

            default:
                OfficialAuthorBadge.Visibility = Visibility.Collapsed;
                SigHeadlineText.Text = "⛔ " + v.Headline;
                SigBannerBorder.Background = MakeOpaqueBlend("#2E141C", "#2E141C");
                SigBannerBorder.BorderBrush = TryBrush("DangerBrush", "#FF7184");
                SigHeadlineText.Foreground = TryBrush("DangerBrush", "#FF7184");
                InstallBtn.Content = Loc.T("⛔ Blocked (Invalid Signature)", "⛔ Заблокировано (ошибка подписи)");
                InstallBtn.IsEnabled = false;
                StatusFooterText.Text = Loc.T("Corrupted or forged plugins cannot be installed.", "Повреждённые или подделанные плагины заблокированы.");
                break;
        }
    }

    private static string BuildPayloadSummary(MtpPluginPackage pkg)
    {
        var p = pkg.Payload;
        var sb = new StringBuilder();
        sb.AppendLine(Loc.T(
            $"• Tweaks: {p.CustomTweaks.Count}   • Mods: {p.Mods.Count}   • Profiles: {p.CustomProfiles.Count}   • Mini-Apps: {p.MiniApps.Count}",
            $"• Твики: {p.CustomTweaks.Count}   • Моды: {p.Mods.Count}   • Профили: {p.CustomProfiles.Count}   • Мини-программы: {p.MiniApps.Count}"));

        foreach (var tw in p.CustomTweaks.Take(5))
            sb.AppendLine($"  + [Tweak] {tw.Name}");
        foreach (var mod in p.Mods.Take(5))
            sb.AppendLine($"  + [Mod:{mod.Kind}] {mod.Name} v{mod.Version}");
        foreach (var prof in p.CustomProfiles.Take(3))
            sb.AppendLine($"  + [Profile] {prof.Name} ({prof.TweakIds.Count})");
        foreach (var app in p.MiniApps.Take(3))
            sb.AppendLine($"  + [App] {app.Name}");

        if (p.EnableTweakIds.Count > 0)
            sb.AppendLine(Loc.T($"  • Auto-enables tweaks: {string.Join(", ", p.EnableTweakIds)}", $"  • Авто-активация твиков: {string.Join(", ", p.EnableTweakIds)}"));
        if (p.NotificationStyler != null)
            sb.AppendLine(Loc.T(
                $"  • Notification Center Styler: preset \"{p.NotificationStyler.PresetId}\" (opacity {p.NotificationStyler.OpacityPercent}%, radius {p.NotificationStyler.CornerRadius}px)",
                $"  • Стилизатор Центра уведомлений Win11: пресет «{p.NotificationStyler.PresetId}» (непрозрачность {p.NotificationStyler.OpacityPercent}%, скругление {p.NotificationStyler.CornerRadius}px)"));
        if (p.EnableAutostart)
            sb.AppendLine(Loc.T("  • Auto-start at Windows logon: Enabled (background tray)", "  • Автозапуск при старте Windows: Вкл (в трее)"));

        return sb.ToString().TrimEnd();
    }

    private Brush TryBrush(string key, string fallbackHex)
    {
        if (Application.Current?.TryFindResource(key) is Brush b) return b;
        return new SolidColorBrush((Color)ColorConverter.ConvertFromString(fallbackHex));
    }

    private Brush MakeOpaqueBrush(string key, string fallbackHex)
    {
        if (Application.Current?.TryFindResource(key) is SolidColorBrush scb)
        {
            var c = scb.Color;
            return new SolidColorBrush(Color.FromArgb(255, c.R, c.G, c.B));
        }
        return new SolidColorBrush((Color)ColorConverter.ConvertFromString(fallbackHex));
    }

    private Brush MakeOpaqueBlend(string hex, string fallbackHex) =>
        new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex ?? fallbackHex));

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed && e.OriginalSource is FrameworkElement fe && fe.GetType().Name != "Button")
        {
            try { DragMove(); } catch { }
        }
    }

    private void CancelBtn_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private async void InstallBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_verification.Package is null || !_verification.IsSafeToInstall)
            return;

        InstallBtn.IsEnabled = false;
        try
        {
            var res = PluginSystemService.InstallPackage(_state.MemoryPath, _verification.Package, allowThirdParty: true);
            InstallResult = res;
            if (res.Ok)
            {
                await _state.ReloadAsync(Owner ?? Application.Current?.MainWindow);
                MessageBox.Show(res.Message, Loc.T("Plugin Installed", "Плагин установлен"), MessageBoxButton.OK, MessageBoxImage.Information);
                DialogResult = true;
                Close();
            }
            else
            {
                InstallBtn.IsEnabled = true;
                MessageBox.Show(res.Message, Loc.T("Install Failed", "Ошибка установки"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        catch (Exception ex)
        {
            InstallBtn.IsEnabled = true;
            MessageBox.Show(ex.Message, Loc.T("Install Error", "Ошибка"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
