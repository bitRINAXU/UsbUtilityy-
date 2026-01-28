using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace UsbUtility
{
    public partial class MainWindow : Window
    {
        DriveInfo usb;
        readonly string logDir;
        readonly string logFile;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool SetVolumeLabel(string lpRootPathName, string lpVolumeName);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool GetVolumeInformation(
            string lpRootPathName,
            StringBuilder lpVolumeNameBuffer,
            int nVolumeNameSize,
            out uint lpVolumeSerialNumber,
            out uint lpMaximumComponentLength,
            out uint lpFileSystemFlags,
            StringBuilder lpFileSystemNameBuffer,
            int nFileSystemNameSize
        );

        public MainWindow()
        {
            InitializeComponent();

            logDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs");
            Directory.CreateDirectory(logDir);
            logFile = Path.Combine(logDir, "log_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss") + ".txt");

            CopyBar.Value = 0;
            UsageBar.Value = 0;
            CopyText.Text = "";
            WipeInfoBox.Text = "";

            RefreshDrives();
            Log("Запуск.");
        }

        void Log(string msg)
        {
            var line = "[" + DateTime.Now.ToString("HH:mm:ss") + "] " + msg;
            LogBox.AppendText(line + Environment.NewLine);
            LogBox.ScrollToEnd();
            File.AppendAllText(logFile, line + Environment.NewLine);
        }

        void WipeInfo(string msg)
        {
            WipeInfoBox.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + msg + Environment.NewLine);
            WipeInfoBox.ScrollToEnd();
        }

        void RefreshDrives()
        {
            DrivesCombo.Items.Clear();

            var list = DriveInfo.GetDrives()
                .Where(d => d.DriveType == DriveType.Removable && d.IsReady)
                .OrderBy(d => d.Name)
                .ToList();

            foreach (var d in list)
            {
                string label = "";
                try { label = d.VolumeLabel; } catch { }
                DrivesCombo.Items.Add(d.Name + " " + label);
            }

            if (DrivesCombo.Items.Count > 0) DrivesCombo.SelectedIndex = 0;
            else
            {
                usb = null;
                InfoText.Text = "Флешка не найдена.";
                UsageBar.Value = 0;
                FilesList.Items.Clear();
            }
        }

        void UpdateInfo()
        {
            if (usb == null || !usb.IsReady) return;

            long total = usb.TotalSize;
            long free = usb.TotalFreeSpace;
            long used = total - free;
            double usedPct = total == 0 ? 0 : used * 100.0 / total;

            InfoText.Text =
                "Буква: " + usb.Name + Environment.NewLine +
                "Метка: " + SafeLabel(usb) + Environment.NewLine +
                "ФС: " + usb.DriveFormat + Environment.NewLine +
                "Всего: " + FormatBytes(total) + Environment.NewLine +
                "Свободно: " + FormatBytes(free) + Environment.NewLine +
                "Занято: " + FormatBytes(used) + " (" + usedPct.ToString("0.0") + "%)";

            UsageBar.Value = usedPct;
            LabelBox.Text = SafeLabel(usb);
        }

        string SafeLabel(DriveInfo d)
        {
            try { return d.VolumeLabel; } catch { return ""; }
        }

        string FormatBytes(long bytes)
        {
            string[] suf = { "B", "KB", "MB", "GB", "TB" };
            double b = bytes;
            int i = 0;
            while (b >= 1024 && i < suf.Length - 1)
            {
                b /= 1024;
                i++;
            }
            return b.ToString("0.##") + " " + suf[i];
        }

        void Refresh_Click(object sender, RoutedEventArgs e)
        {
            RefreshDrives();
            Log("Обновление списка флешек.");
        }

        void DrivesCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (DrivesCombo.SelectedItem == null) return;
            var s = DrivesCombo.SelectedItem.ToString();
            if (string.IsNullOrEmpty(s) || s.Length < 3) return;

            var drive = s.Substring(0, 3);
            usb = new DriveInfo(drive);

            UpdateInfo();
            Log("Выбрана: " + usb.Name + " (" + SafeLabel(usb) + ")");
        }

        void OpenExplorer_Click(object sender, RoutedEventArgs e)
        {
            if (usb == null) return;
            try
            {
                Process.Start("explorer.exe", usb.RootDirectory.FullName);
                Log("Открыт проводник: " + usb.RootDirectory.FullName);
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show(ex.Message);
                Log("Ошибка открытия проводника: " + ex.Message);
            }
        }

        string GetFsName(string root)
        {
            uint sn, mcl, flags;
            var vol = new StringBuilder(261);
            var fs = new StringBuilder(261);
            bool ok = GetVolumeInformation(root, vol, vol.Capacity, out sn, out mcl, out flags, fs, fs.Capacity);
            if (!ok) return "";
            return fs.ToString();
        }

        string NormalizeLabel(string root, string label)
        {
            label = (label ?? "").Trim();

            var invalid = new[] { "\\", "/", ":", "*", "?", "\"", "<", ">", "|" };
            foreach (var s in invalid) label = label.Replace(s, "");

            var fs = GetFsName(root).ToUpperInvariant();
            int max = 32;
            if (fs == "FAT" || fs == "FAT32" || fs == "EXFAT") max = 11;
            if (label.Length > max) label = label.Substring(0, max);

            return label.Trim();
        }

        void Rename_Click(object sender, RoutedEventArgs e)
        {
            if (usb == null) return;

            var root = usb.RootDirectory.FullName;
            var newLabel = NormalizeLabel(root, LabelBox.Text);

            if (string.IsNullOrWhiteSpace(newLabel))
            {
                System.Windows.MessageBox.Show("Имя пустое или содержит недопустимые символы.");
                return;
            }

            bool ok = SetVolumeLabel(root, newLabel);
            if (!ok)
            {
                int err = Marshal.GetLastWin32Error();
                System.Windows.MessageBox.Show("Не удалось переименовать. Код ошибки: " + err);
                Log("Ошибка переименования. Win32=" + err);
                return;
            }

            Log("Переименовано: " + root + " -> " + newLabel);
            RefreshDrives();
            UpdateInfo();
        }

        async void ListAll_Click(object sender, RoutedEventArgs e)
        {
            if (usb == null) return;

            FilesList.Items.Clear();
            Log("Сканирование файлов...");

            try
            {
                string root = usb.RootDirectory.FullName;
                var files = await Task.Run(() => EnumerateFilesSafe(root, null, 80000));
                foreach (var f in files) FilesList.Items.Add(f);
                Log("Файлов: " + files.Count);
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show(ex.Message);
                Log("Ошибка сканирования: " + ex.Message);
            }
        }

        async void Search_Click(object sender, RoutedEventArgs e)
        {
            if (usb == null) return;

            var q = (SearchBox.Text ?? "").Trim();
            if (q.Length == 0) return;

            FilesList.Items.Clear();
            Log("Поиск: " + q);

            try
            {
                string root = usb.RootDirectory.FullName;
                var files = await Task.Run(() => EnumerateFilesSafe(root, q, 25000));
                foreach (var f in files) FilesList.Items.Add(f);
                Log("Совпадений: " + files.Count);
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show(ex.Message);
                Log("Ошибка поиска: " + ex.Message);
            }
        }

        List<string> EnumerateFilesSafe(string root, string contains, int limit)
        {
            var result = new List<string>(Math.Min(limit, 4096));
            var stack = new Stack<string>();
            stack.Push(root);

            while (stack.Count > 0 && result.Count < limit)
            {
                var dir = stack.Pop();

                string[] subDirs = null;
                string[] files = null;

                try { subDirs = Directory.GetDirectories(dir); } catch { }
                try { files = Directory.GetFiles(dir); } catch { }

                if (files != null)
                {
                    foreach (var f in files)
                    {
                        if (result.Count >= limit) break;

                        if (contains == null)
                        {
                            result.Add(f);
                        }
                        else
                        {
                            var name = Path.GetFileName(f);
                            if (!string.IsNullOrEmpty(name) && name.IndexOf(contains, StringComparison.OrdinalIgnoreCase) >= 0)
                                result.Add(f);
                        }
                    }
                }

                if (subDirs != null)
                {
                    foreach (var sd in subDirs)
                    {
                        if (result.Count >= limit) break;
                        stack.Push(sd);
                    }
                }
            }

            return result;
        }

        async void CopyToUsb_Click(object sender, RoutedEventArgs e)
        {
            if (usb == null) return;

            var dlg = new Microsoft.Win32.OpenFileDialog();
            dlg.Multiselect = true;
            dlg.Title = "Выбери файлы для копирования НА флешку";
            if (dlg.ShowDialog() != true) return;

            await CopyFilesToUsbAsync(dlg.FileNames);
        }

        async void CopyFromUsb_Click(object sender, RoutedEventArgs e)
        {
            if (usb == null) return;

            var selected = FilesList.SelectedItems.Cast<string>().ToArray();
            if (selected.Length == 0)
            {
                System.Windows.MessageBox.Show("Выдели файлы в списке (или сначала нажми “Показать все”).");
                return;
            }

            var dest = PickFolder();
            if (dest == null) return;

            await CopyFilesAsync(selected, dest);
        }

        string PickFolder()
        {
            var dlg = new System.Windows.Forms.FolderBrowserDialog();
            dlg.Description = "Выбери папку назначения";
            var r = dlg.ShowDialog();
            if (r == System.Windows.Forms.DialogResult.OK) return dlg.SelectedPath;
            return null;
        }

        async Task CopyFilesToUsbAsync(string[] paths)
        {
            if (usb == null) return;

            var expanded = await Task.Run(() => ExpandToFiles(paths).ToArray());
            if (expanded.Length == 0)
            {
                System.Windows.MessageBox.Show("Не найдено файлов для копирования.");
                return;
            }

            Log("Копирование НА флешку: " + expanded.Length + " файлов.");
            await CopyFilesAsync(expanded, usb.RootDirectory.FullName);
            UpdateInfo();
        }

        IEnumerable<string> ExpandToFiles(IEnumerable<string> paths)
        {
            foreach (var p in paths)
            {
                if (File.Exists(p))
                {
                    yield return p;
                }
                else if (Directory.Exists(p))
                {
                    IEnumerable<string> files = null;
                    try { files = Directory.EnumerateFiles(p, "*", SearchOption.AllDirectories); } catch { }
                    if (files != null)
                    {
                        foreach (var f in files) yield return f;
                    }
                }
            }
        }

        async Task CopyFilesAsync(string[] files, string destRoot)
        {
            CopyBar.Value = 0;
            CopyText.Text = "";

            long totalBytes = 0;
            foreach (var f in files)
            {
                try { totalBytes += new FileInfo(f).Length; } catch { }
            }
            if (totalBytes <= 0) totalBytes = files.Length;

            try
            {
                await Task.Run(() =>
                {
                    long done = 0;
                    for (int i = 0; i < files.Length; i++)
                    {
                        var src = files[i];
                        if (!File.Exists(src)) continue;

                        var name = Path.GetFileName(src);
                        if (string.IsNullOrEmpty(name)) name = "file_" + i;

                        var dest = Path.Combine(destRoot, name);

                        long len = 1;
                        try { len = new FileInfo(src).Length; } catch { }

                        try { File.Copy(src, dest, true); } catch { }

                        done += len;
                        int pct = (int)Math.Max(0, Math.Min(100, done * 100.0 / totalBytes));

                        Dispatcher.Invoke(() =>
                        {
                            CopyBar.Value = pct;
                            CopyText.Text = "Готово: " + pct + "%";
                        });
                    }
                });

                CopyBar.Value = 100;
                CopyText.Text = "Готово: 100%";
                Log("Копирование завершено.");
                UpdateInfo();
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show(ex.Message);
                Log("Ошибка копирования: " + ex.Message);
            }
        }

        void FilesList_PreviewMouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            var item = FilesList.SelectedItem as string;
            if (string.IsNullOrEmpty(item)) return;
            if (!File.Exists(item)) return;

            try
            {
                Process.Start(item);
                Log("Открыт файл: " + item);
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show(ex.Message);
                Log("Ошибка открытия файла: " + ex.Message);
            }
        }

        void Window_DragOver(object sender, DragEventArgs e)
        {
            if (usb == null)
            {
                e.Effects = DragDropEffects.None;
                e.Handled = true;
                return;
            }

            if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effects = DragDropEffects.Copy;
            else e.Effects = DragDropEffects.None;

            e.Handled = true;
        }

        async void Window_Drop(object sender, DragEventArgs e)
        {
            if (usb == null) return;
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;

            var dropped = (string[])e.Data.GetData(DataFormats.FileDrop);
            if (dropped == null || dropped.Length == 0) return;

            var res = System.Windows.MessageBox.Show(
                "Скопировать " + dropped.Length + " элемент(ов) на флешку?",
                "Подтверждение",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question
            );

            if (res != MessageBoxResult.Yes) return;

            await CopyFilesToUsbAsync(dropped);
        }

        async void Wipe_Click(object sender, RoutedEventArgs e)
        {
            if (usb == null) return;

            var res = System.Windows.MessageBox.Show(
                "Удалить ВСЕ данные с флешки " + usb.Name + " ?",
                "Подтверждение",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning
            );

            if (res != MessageBoxResult.Yes) return;

            WipeInfoBox.Clear();
            WipeInfo("Старт удаления: " + usb.Name);

            try
            {
                await Task.Run(() => WipeDrive(usb.RootDirectory.FullName));
                WipeInfo("Готово. Флешка очищена.");
                Log("Очищено: " + usb.Name);
                FilesList.Items.Clear();
                UpdateInfo();
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show(ex.Message);
                WipeInfo("Ошибка: " + ex.Message);
                Log("Ошибка очистки: " + ex.Message);
            }
        }

        void WipeDrive(string root)
        {
            string[] dirs = null;
            string[] files = null;

            try { files = Directory.GetFiles(root); } catch { }
            try { dirs = Directory.GetDirectories(root); } catch { }

            if (files != null)
            {
                foreach (var f in files)
                {
                    try
                    {
                        File.SetAttributes(f, FileAttributes.Normal);
                        File.Delete(f);
                        Dispatcher.Invoke(() => WipeInfo("Удалён файл: " + f));
                    }
                    catch
                    {
                        Dispatcher.Invoke(() => WipeInfo("Не удалось удалить: " + f));
                    }
                }
            }

            if (dirs != null)
            {
                foreach (var d in dirs)
                {
                    try
                    {
                        DeleteDirectoryHard(d);
                        Dispatcher.Invoke(() => WipeInfo("Удалена папка: " + d));
                    }
                    catch
                    {
                        Dispatcher.Invoke(() => WipeInfo("Не удалось удалить папку: " + d));
                    }
                }
            }
        }

        void DeleteDirectoryHard(string dir)
        {
            IEnumerable<string> files = null;
            try { files = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories); } catch { }

            if (files != null)
            {
                foreach (var f in files)
                {
                    try { File.SetAttributes(f, FileAttributes.Normal); } catch { }
                }
            }

            Directory.Delete(dir, true);
        }
    }
}
