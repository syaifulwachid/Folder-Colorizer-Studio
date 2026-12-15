using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FolderColorizer.Core;
using FolderColorizer.Models;
using Microsoft.Win32;

namespace FolderColorizer;

public partial class MainWindow : Window
{
    private readonly FolderColorService _service = new();
    private readonly List<string> _targetFolders = [];
    private readonly ObservableCollection<ColorPreset> _presets = [];
    private BitmapSource _baseFolderIcon;
    private Color _currentColor = Color.FromRgb(26, 188, 156);
    private bool _suppressHexUpdate;
    private bool _isInitializing = true;

    public MainWindow(IEnumerable<string>? initialFolders = null)
    {
        InitializeComponent();

        var settings = AppSettingsRepository.Load();
        IconStyleComboBox.SelectedIndex = (int)settings.IconStyle;
        ModeComboBox.SelectedIndex = (int)settings.ColorizeMode;
        AutoReloadOneCommanderCheck.IsChecked = settings.AutoReloadOneCommander;
        _baseFolderIcon = SystemIconExtractor.GetBaseFolderIcon(settings.IconStyle, 256);

        foreach (var preset in PaletteRepository.Load())
            _presets.Add(preset);

        PaletteItemsControl.ItemsSource = _presets;

        ColorWheel.SelectedColorChanged += OnWheelColorChanged;
        ColorWheel.SetColor(_currentColor, raiseEvent: false);

        _isInitializing = false;

        if (initialFolders != null)
        {
            SetTargetFolders(initialFolders);
        }

        UpdatePreview();
        UpdateContextMenuButton();
        UpdateOneCommanderButton();
    }

    private void SetTargetFolders(IEnumerable<string> folders)
    {
        _targetFolders.Clear();
        foreach (string f in folders.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase))
            _targetFolders.Add(Path.GetFullPath(f));

        if (_targetFolders.Count == 0)
        {
            TargetFolderText.Text = "Tarik & lepas (Drag & Drop) folder ke jendela ini, atau klik Pilih Folder...";
            StatusBadgeBorder.Visibility = Visibility.Collapsed;
            _baseFolderIcon = SystemIconExtractor.ExtractDefaultFolderIcon(256);
            UpdatePreview();
            return;
        }

        var firstStatus = _service.InspectFolder(_targetFolders[0]);
        TargetFolderText.Text = _targetFolders.Count == 1
            ? firstStatus.FolderPath
            : $"{firstStatus.FolderPath} (+{_targetFolders.Count - 1} folder lainnya)";

        // Show badge (explicitly highlights Legacy Folder Colorizer 2 folders!)
        StatusBadgeBorder.Visibility = Visibility.Visible;
        StatusBadgeText.Text = firstStatus.StatusBadge;
        if (firstStatus.IsLegacyFolderColorizer2)
        {
            StatusBadgeBorder.Background = new SolidColorBrush(Color.FromRgb(120, 53, 15));
            StatusBadgeText.Foreground = new SolidColorBrush(Color.FromRgb(253, 230, 138));
            FooterStatusText.Text = "Terdeteksi folder lama hasil Folder Colorizer 2 — siap diwarnai ulang atau di-restore dengan aman.";
        }
        else if (firstStatus.IsColored)
        {
            StatusBadgeBorder.Background = new SolidColorBrush(Color.FromRgb(22, 78, 99));
            StatusBadgeText.Foreground = new SolidColorBrush(Color.FromRgb(165, 243, 252));
            FooterStatusText.Text = "Folder ini sudah diwarnai. Pilih warna baru atau klik Restore Asli.";
        }
        else
        {
            StatusBadgeBorder.Background = new SolidColorBrush(Color.FromRgb(45, 55, 72));
            StatusBadgeText.Foreground = new SolidColorBrush(Color.FromRgb(147, 197, 253));
            FooterStatusText.Text = "Folder standar siap diwarnai.";
        }

        // Load clean original icon for live preview (only use OriginalIcon if it's a non-default custom icon)
        BitmapSource? customOriginal = null;
        if (!string.IsNullOrWhiteSpace(firstStatus.OriginalIconPath) &&
            !FolderColorService.IsSystemDefaultFolderIcon(firstStatus.OriginalIconPath, firstStatus.OriginalIconIndex))
        {
            customOriginal = SystemIconExtractor.TryExtractFromIconSource(firstStatus.OriginalIconPath, firstStatus.OriginalIconIndex);
        }

        _baseFolderIcon = customOriginal ?? SystemIconExtractor.GetBaseFolderIcon(CurrentIconStyle, 256);

        UpdatePreview();
    }

    private FolderIconStyle CurrentIconStyle =>
        IconStyleComboBox?.SelectedIndex switch
        {
            1 => FolderIconStyle.FluentRounded,
            2 => FolderIconStyle.WindowsSystem,
            _ => FolderIconStyle.FlatModern
        };

    private ColorizeMode CurrentMode =>
        ModeComboBox?.SelectedIndex == 1 ? ColorizeMode.VibrantTint : ColorizeMode.LuminanceTint;

    private void UpdatePreview()
    {
        if (PreviewImage == null || _baseFolderIcon == null) return;
        PreviewImage.Source = IconColorizer.Colorize(_baseFolderIcon, _currentColor, CurrentMode);
    }

    private void OnWheelColorChanged(Color color)
    {
        _currentColor = color;
        _suppressHexUpdate = true;
        HexTextBox.Text = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        ColorNameTextBox.Text = IconColorizer.SuggestColorName(color);
        _suppressHexUpdate = false;
        UpdatePreview();
    }

    private void BrightnessSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (ColorWheel == null) return;
        ColorWheel.Brightness = e.NewValue;
        if (BrightnessValueText != null)
            BrightnessValueText.Text = $"{Math.Round(e.NewValue * 100)}%";
    }

    private void IconStyleComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing) return;
        SaveCurrentSettings();
        _baseFolderIcon = SystemIconExtractor.GetBaseFolderIcon(CurrentIconStyle, 256);
        UpdatePreview();
        FooterStatusText.Text = $"Gaya ikon diubah ke {CurrentIconStyle} (otomatis berlaku untuk menu klik kanan).";
    }

    private void ModeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing) return;
        SaveCurrentSettings();
        UpdatePreview();
    }

    private void SaveCurrentSettings()
    {
        AppSettingsRepository.Save(new AppSettings
        {
            IconStyle = CurrentIconStyle,
            ColorizeMode = CurrentMode,
            AutoReloadOneCommander = AutoReloadOneCommanderCheck?.IsChecked == true
        });
    }

    private void AutoReloadOneCommander_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        SaveCurrentSettings();
        FooterStatusText.Text = AutoReloadOneCommanderCheck.IsChecked == true
            ? "Auto-Reload OneCommander aktif — OneCommander otomatis reload setiap ganti warna."
            : "Auto-Reload OneCommander nonaktif — gunakan tombol 'Reload OneCommander' kapan saja.";
    }

    private void HexTextBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            ApplyHexText();
    }

    private void HexTextBox_LostFocus(object sender, RoutedEventArgs e)
    {
        ApplyHexText();
    }

    private void ApplyHexText()
    {
        if (_suppressHexUpdate) return;
        string raw = HexTextBox.Text.Trim();
        if (!raw.StartsWith('#')) raw = "#" + raw;
        try
        {
            if (ColorConverter.ConvertFromString(raw) is Color c)
            {
                _currentColor = c;
                ColorWheel.SetColor(c, raiseEvent: false);
                var (_, _, v) = IconColorizer.RgbToHsv(c);
                BrightnessSlider.Value = Math.Clamp(v, 0.1, 1.0);
                ColorNameTextBox.Text = IconColorizer.SuggestColorName(c);
                UpdatePreview();
            }
        }
        catch { }
    }

    private void BrowseFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog
        {
            Title = "Pilih Folder untuk Diwarnai",
            Multiselect = true
        };
        if (dlg.ShowDialog(this) == true && dlg.FolderNames.Length > 0)
        {
            SetTargetFolders(dlg.FolderNames);
        }
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths)
        {
            var dirs = paths.Where(Directory.Exists).ToList();
            if (dirs.Count > 0)
                SetTargetFolders(dirs);
        }
    }

    private void ApplyColor_Click(object sender, RoutedEventArgs e)
    {
        if (_targetFolders.Count == 0)
        {
            BrowseFolder_Click(sender, e);
            if (_targetFolders.Count == 0) return;
        }

        try
        {
            for (int i = 0; i < _targetFolders.Count; i++)
            {
                bool isLast = i == _targetFolders.Count - 1;
                _service.ApplyColor(_targetFolders[i], _currentColor, CurrentMode, CurrentIconStyle, refreshShell: isLast);
            }

            SetTargetFolders(_targetFolders);
            FooterStatusText.Text = $"Berhasil mewarnai {_targetFolders.Count} folder dengan {_currentColor}!";
        }
        catch (UnauthorizedAccessException)
        {
            var res = MessageBox.Show(
                "Akses ditolak saat mengubah folder ini. Jalankan ulang sebagai Administrator?",
                "Akses Ditolak",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (res == MessageBoxResult.Yes)
            {
                var args = new List<string> { $"/c:{_currentColor.R}:{_currentColor.G}:{_currentColor.B}" };
                args.AddRange(_targetFolders);
                App.RelaunchAsAdmin(args);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Gagal menerapkan warna:\n{ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Restore_Click(object sender, RoutedEventArgs e)
    {
        if (_targetFolders.Count == 0)
        {
            FooterStatusText.Text = "Pilih atau tarik folder terlebih dahulu untuk di-restore.";
            return;
        }

        try
        {
            for (int i = 0; i < _targetFolders.Count; i++)
            {
                bool isLast = i == _targetFolders.Count - 1;
                _service.RestoreFolder(_targetFolders[i], refreshShell: isLast);
            }

            SetTargetFolders(_targetFolders);
            FooterStatusText.Text = $"Berhasil mengembalikan {_targetFolders.Count} folder ke ikon asli!";
        }
        catch (UnauthorizedAccessException)
        {
            var res = MessageBox.Show(
                "Akses ditolak saat me-restore folder ini. Jalankan ulang sebagai Administrator?",
                "Akses Ditolak",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (res == MessageBoxResult.Yes)
            {
                var args = new List<string> { "/c:_" };
                args.AddRange(_targetFolders);
                App.RelaunchAsAdmin(args);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Gagal me-restore folder:\n{ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void AddPreset_Click(object sender, RoutedEventArgs e)
    {
        string name = string.IsNullOrWhiteSpace(ColorNameTextBox.Text)
            ? IconColorizer.SuggestColorName(_currentColor)
            : ColorNameTextBox.Text.Trim();

        if (_presets.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            FooterStatusText.Text = $"Warna '{name}' sudah ada di palet.";
            return;
        }

        _presets.Add(ColorPreset.FromColor(name, _currentColor));
        SavePaletteAndSyncMenu();
        FooterStatusText.Text = $"Warna '{name}' ditambahkan ke palet.";
    }

    private void PresetCard_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ColorPreset preset })
        {
            _currentColor = preset.WpfColor;
            ColorWheel.SetColor(_currentColor, raiseEvent: false);
            var (_, _, v) = IconColorizer.RgbToHsv(_currentColor);
            BrightnessSlider.Value = Math.Clamp(v, 0.1, 1.0);
            _suppressHexUpdate = true;
            HexTextBox.Text = preset.Hex;
            ColorNameTextBox.Text = preset.Name;
            _suppressHexUpdate = false;
            UpdatePreview();
            FooterStatusText.Text = $"Palet '{preset.Name}' ({preset.Hex}) dipilih. Klik 'Terapkan Warna' untuk apply.";
        }
    }

    private void PresetCard_RightClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ColorPreset preset })
        {
            if (_presets.Count <= 1) return;
            _presets.Remove(preset);
            SavePaletteAndSyncMenu();
            FooterStatusText.Text = $"Warna '{preset.Name}' dihapus dari palet.";
        }
    }

    private void ImportLegacyPalette_Click(object sender, RoutedEventArgs e)
    {
        var legacy = LegacyCompatHelper.ReadLegacyPalette();
        if (legacy.Count == 0)
        {
            FooterStatusText.Text = "File colors.txt milik Folder Colorizer 2 tidak ditemukan atau kosong.";
            return;
        }

        int added = 0;
        foreach (var item in legacy)
        {
            if (!_presets.Any(p => p.Name.Equals(item.Name, StringComparison.OrdinalIgnoreCase)))
            {
                _presets.Add(item);
                added++;
            }
        }

        SavePaletteAndSyncMenu();
        FooterStatusText.Text = added > 0
            ? $"Berhasil mengimpor {added} warna dari Folder Colorizer 2!"
            : "Semua warna dari Folder Colorizer 2 sudah ada di palet.";
    }

    private string SelectedTemplateName =>
        (PaletteTemplateComboBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Modern Balanced";

    private void ApplyPaletteTemplate_Click(object sender, RoutedEventArgs e)
    {
        string templateName = SelectedTemplateName;
        var items = PaletteRepository.GetTemplate(templateName);
        _presets.Clear();
        foreach (var item in items)
            _presets.Add(item);

        SavePaletteAndSyncMenu();
        FooterStatusText.Text = $"Template '{templateName}' ({items.Count} warna) diterapkan & disinkronkan ke menu klik kanan!";
    }

    private void MergePaletteTemplate_Click(object sender, RoutedEventArgs e)
    {
        string templateName = SelectedTemplateName;
        var items = PaletteRepository.GetTemplate(templateName);
        int added = 0;
        foreach (var item in items)
        {
            if (!_presets.Any(p => p.Name.Equals(item.Name, StringComparison.OrdinalIgnoreCase)))
            {
                _presets.Add(item);
                added++;
            }
        }

        SavePaletteAndSyncMenu();
        FooterStatusText.Text = added > 0
            ? $"Berhasil menambahkan {added} warna dari template '{templateName}' ke palet Anda!"
            : $"Semua warna dari template '{templateName}' sudah ada di palet Anda.";
    }

    private void ToggleContextMenu_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (ContextMenuRegistrar.IsRegistered())
            {
                ContextMenuRegistrar.Unregister();
                FooterStatusText.Text = "Menu klik kanan 'Colorize! (Studio)' berhasil dihapus.";
            }
            else
            {
                ContextMenuRegistrar.Register(_presets);
                FooterStatusText.Text = "Menu klik kanan 'Colorize! (Studio)' berhasil dipasang di Windows Explorer!";
            }
            UpdateContextMenuButton();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Gagal mengatur menu klik kanan:\n{ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void FlushCache_Click(object sender, RoutedEventArgs e)
    {
        ExplorerRefresher.ForceFlushIconCache();
        FooterStatusText.Text = "Cache ikon Windows Explorer berhasil di-refresh.";
    }

    private void SavePaletteAndSyncMenu()
    {
        PaletteRepository.Save(_presets);
        if (ContextMenuRegistrar.IsRegistered())
        {
            ContextMenuRegistrar.Register(_presets);
        }
    }

    private void UpdateContextMenuButton()
    {
        ContextMenuBtn.Content = ContextMenuRegistrar.IsRegistered()
            ? "Hapus Menu Klik Kanan"
            : "Pasang Menu Klik Kanan";
    }

    private void UpdateOneCommanderButton()
    {
        if (!OneCommanderHelper.IsInstalled())
        {
            OneCommanderBtn.Visibility = Visibility.Collapsed;
            ReloadOneCommanderBtn.Visibility = Visibility.Collapsed;
            AutoReloadOneCommanderCheck.Visibility = Visibility.Collapsed;
            return;
        }

        OneCommanderBtn.Visibility = Visibility.Visible;
        ReloadOneCommanderBtn.Visibility = Visibility.Visible;
        AutoReloadOneCommanderCheck.Visibility = Visibility.Visible;

        if (OneCommanderHelper.IsCustomFolderIconsEnabled())
        {
            OneCommanderBtn.Content = "OneCommander: Aktif ✓";
            OneCommanderBtn.IsEnabled = false;
        }
        else
        {
            OneCommanderBtn.Content = "Aktifkan OneCommander";
            OneCommanderBtn.IsEnabled = true;
        }
    }

    private void ReloadOneCommander_Click(object sender, RoutedEventArgs e)
    {
        bool reloaded = OneCommanderHelper.ReloadIfRunning();
        FooterStatusText.Text = reloaded
            ? "OneCommander berhasil di-reload! Warna folder terbaru kini tampil."
            : "OneCommander sedang tidak berjalan.";
    }

    private void OpenEcosystemWebsite_Click(object sender, RoutedEventArgs e)
    {
        AboutWindow.LaunchUrl("https://syaifulwachid.github.io/Production-Landing-Page-FTTH-Design-Planner-v3.6.9/#ekosistem");
    }

    private void OpenAbout_Click(object sender, RoutedEventArgs e)
    {
        var about = new AboutWindow { Owner = this };
        about.ShowDialog();
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }

    private void MinimizeWindow_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void CloseWindow_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void EnableOneCommander_Click(object sender, RoutedEventArgs e)
    {
        var confirm = MessageBox.Show(
            "OneCommander perlu ditutup sebentar dan dibuka ulang agar pengaturan 'ExtractAllFolderIcons = True' tersimpan.\nLanjutkan?",
            "Aktifkan Ikon Custom OneCommander",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes) return;

        try
        {
            bool ok = OneCommanderHelper.EnableCustomFolderIcons(restartIfRunning: true);
            UpdateOneCommanderButton();
            FooterStatusText.Text = ok
                ? "OneCommander berhasil dikonfigurasi! Ikon folder berwarna kini tampil di OneCommander."
                : "Gagal memperbarui konfigurasi OneCommander.";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Gagal mengaktifkan dukungan OneCommander:\n{ex.Message}", "Error",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
