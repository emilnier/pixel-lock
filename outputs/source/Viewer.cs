using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
[assembly: AssemblyTitle("Pixel Lock")]
[assembly: AssemblyDescription("图片细节对照查看器")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace PixelLock
{
    internal sealed class Viewer
    {
        internal readonly Window Window;
        private readonly ImageSurface surface = new ImageSurface();
        private readonly FrameLoader loader;
        private readonly Button empty, zoomLabel, previous, next, pickFolder;
        private readonly StackPanel tools;
        private readonly Border notice, dropHint;
        private readonly TextBlock noticeText, fileName, sizeLabel, counter;
        private Album album;
        private int index, openSerial;
        private bool firstFrame, closed, opening, moving, closeAfterMove;
        private string pickDirectory;
        private readonly FullScreenMode fullScreen;
        private IntPtr windowHandle;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr handle, int attribute, ref int value, int size);

        internal Viewer()
        {
            using (var xaml = Assembly.GetExecutingAssembly().GetManifestResourceStream("PixelLock.MainWindow.xaml"))
                Window = (Window)XamlReader.Load(xaml);
            fullScreen = new FullScreenMode(Window);
            Find<Grid>("SurfaceHost").Children.Add(surface);
            empty = Find<Button>("Empty");
            zoomLabel = Find<Button>("ZoomLabel");
            previous = Find<Button>("Prev");
            next = Find<Button>("Next");
            pickFolder = Find<Button>("PickFolder");
            tools = Find<StackPanel>("Tools");
            notice = Find<Border>("Notice");
            dropHint = Find<Border>("DropHint");
            noticeText = Find<TextBlock>("NoticeText");
            fileName = Find<TextBlock>("FileName");
            sizeLabel = Find<TextBlock>("SizeLabel");
            counter = Find<TextBlock>("Counter");
            previous.IsEnabled = next.IsEnabled = tools.IsEnabled = false;
            loader = new FrameLoader((collection, at, bitmap, error) =>
                Window.Dispatcher.BeginInvoke(new Action(() => Present(collection, at, bitmap, error))));

            surface.ZoomChanged += () => zoomLabel.Content = (surface.Zoom * 100).ToString("0.##", CultureInfo.InvariantCulture) + "%";
            Find<Button>("OpenFiles").Click += (s, e) => ChooseFiles();
            Find<Button>("OpenFolder").Click += (s, e) => ChooseFolder();
            pickFolder.Click += (s, e) => ChoosePickFolder();
            Find<Button>("FullScreen").Click += (s, e) => ToggleFullScreen();
            empty.Click += (s, e) => ChooseFiles();
            Find<Button>("Fit").Click += (s, e) => surface.Fit();
            Find<Button>("Minus").Click += (s, e) => ChangeZoom(surface.Zoom / 1.25);
            Find<Button>("Plus").Click += (s, e) => ChangeZoom(surface.Zoom * 1.25);
            zoomLabel.Click += (s, e) => ChangeZoom(1);
            previous.Click += (s, e) => Step(-1);
            next.Click += (s, e) => Step(1);
            Window.AddHandler(Button.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                if (album != null) surface.Focus();
            }), true);
            Window.PreviewKeyDown += KeyDown;
            Window.PreviewDragOver += DragOver;
            Window.PreviewDragLeave += (s, e) => dropHint.Visibility = Visibility.Collapsed;
            Window.PreviewDrop += Drop;
            Window.Closed += (s, e) =>
            {
                closed = true;
                ComponentDispatcher.ThreadFilterMessage -= FilterHeldKeys;
                loader.Dispose();
            };
            Window.Closing += (s, e) => { if (moving) { closeAfterMove = true; e.Cancel = true; } };
            Window.SourceInitialized += (s, e) =>
            {
                int enabled = 1;
                windowHandle = new WindowInteropHelper(Window).Handle;
                DwmSetWindowAttribute(windowHandle, 20, ref enabled, sizeof(int));
                ComponentDispatcher.ThreadFilterMessage += FilterHeldKeys;
            };
        }

        // The native repeat bit survives focus changes and nested folder/message dialogs.
        private void FilterHeldKeys(ref MSG message, ref bool handled)
        {
            if (message.hwnd == windowHandle && message.message == 0x0100 &&
                (message.lParam.ToInt64() & (1L << 30)) != 0 &&
                (message.wParam.ToInt32() == 0x20 || message.wParam.ToInt32() == 0x7A)) handled = true;
        }

        private T Find<T>(string name) where T : class { return (T)Window.FindName(name); }

        private void ChooseFiles()
        {
            if (moving) return;
            var dialog = new OpenFileDialog { Title = "选择要对照的图片", Multiselect = true,
                Filter = "图片文件|" + Album.Patterns + "|所有文件|*.*", RestoreDirectory = true };
            if (album != null) dialog.InitialDirectory = Path.GetDirectoryName(album.Paths[index]);
            if (dialog.ShowDialog(Window) == true) OpenInput(dialog.FileNames);
        }

        private sealed class FolderOwner : Forms.IWin32Window
        {
            public IntPtr Handle { get; private set; }
            internal FolderOwner(Window window) { Handle = new WindowInteropHelper(window).Handle; }
        }

        private void ChooseFolder()
        {
            if (moving) return;
            using (var dialog = new Forms.FolderBrowserDialog { Description = "选择图片所在的文件夹", ShowNewFolderButton = false })
            {
                if (album != null) dialog.SelectedPath = Path.GetDirectoryName(album.Paths[index]);
                if (dialog.ShowDialog(new FolderOwner(Window)) == Forms.DialogResult.OK) OpenInput(new[] { dialog.SelectedPath });
            }
        }

        private void ChoosePickFolder()
        {
            if (moving) return;
            using (var dialog = new Forms.FolderBrowserDialog { Description = "选择拣选文件夹（空格将当前原图移入此处）",
                SelectedPath = pickDirectory ?? (album == null ? "" : Path.GetDirectoryName(album.Paths[index])) })
            {
                if (dialog.ShowDialog(new FolderOwner(Window)) == Forms.DialogResult.OK)
                    SetPickDirectory(dialog.SelectedPath);
            }
        }

        private void SetPickDirectory(string path)
        {
            pickDirectory = Path.GetFullPath(path);
            pickFolder.ToolTip = new TextBlock { Text = "空格移动原图到 " + pickDirectory + "\n点击更换拣选文件夹",
                MaxWidth = 540, TextWrapping = TextWrapping.Wrap };
        }

        private void ToggleFullScreen()
        {
            try { fullScreen.Toggle(); }
            catch (System.ComponentModel.Win32Exception ex)
            {
                MessageBox.Show(Window, ex.Message, "无法切换全屏", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var visibility = fullScreen.Active ? Visibility.Collapsed : Visibility.Visible;
            Find<Border>("Header").Visibility = Find<Border>("Footer").Visibility =
                Find<Grid>("Overlays").Visibility = visibility;
            surface.Focus();
        }

        private void DragOver(object sender, DragEventArgs e)
        {
            bool files = e.Data.GetDataPresent(DataFormats.FileDrop);
            e.Effects = files ? DragDropEffects.Copy : DragDropEffects.None;
            dropHint.Visibility = files ? Visibility.Visible : Visibility.Collapsed;
            e.Handled = true;
        }

        private void Drop(object sender, DragEventArgs e)
        {
            dropHint.Visibility = Visibility.Collapsed;
            var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (paths != null && paths.Length > 0) OpenInput(paths);
            e.Handled = true;
        }

        internal async void OpenInput(string[] paths)
        {
            if (moving) return;
            int serial = ++openSerial;
            opening = true;
            try
            {
                var collection = await Task.Run(() => Album.Open(paths));
                if (closed || serial != openSerial) return;
                if (collection.Paths.Length == 0)
                {
                    MessageBox.Show(Window, "所选位置没有可打开的图片。", "Pixel Lock", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                surface.SetFrame(null, null);
                firstFrame = true;
                SelectAlbum(collection);
                surface.Focus();
            }
            catch (Exception ex)
            {
                if (!closed && serial == openSerial) MessageBox.Show(Window, ex.Message, "无法打开所选位置", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally { if (serial == openSerial) opening = false; }
        }

        private void SelectAlbum(Album collection)
        {
            album = collection;
            index = collection == null ? 0 : collection.Start;
            previous.IsEnabled = next.IsEnabled = album != null && album.Paths.Length > 1;
            empty.Visibility = album == null ? Visibility.Visible : Visibility.Collapsed;
            if (album != null)
            {
                ShowSelected();
                return;
            }
            loader.Request(null, 0);
            surface.SetFrame(null, null);
            notice.Visibility = sizeLabel.Visibility = Visibility.Collapsed;
            tools.IsEnabled = false;
            Window.Title = "Pixel Lock · 图片查看器";
            fileName.Text = "滚轮缩放   ·   拖动平移   ·   ← → 切图";
            fileName.ToolTip = null;
            zoomLabel.Content = "100%";
            counter.Text = "0 / 0";
        }

        private void Step(int direction)
        {
            if (moving || album == null || album.Paths.Length < 2) return;
            index = album.Next(index, direction);
            ShowSelected();
            surface.Focus();
        }

        private void ShowSelected()
        {
            var path = album.Paths[index];
            fileName.Text = Path.GetFileName(path);
            fileName.ToolTip = path;
            Window.Title = fileName.Text + " · Pixel Lock";
            counter.Text = (index + 1) + " / " + album.Paths.Length;
            var hit = loader.Request(album, index);
            if (hit != null) { Present(album, index, hit, null); return; }
            sizeLabel.Visibility = Visibility.Collapsed;
            tools.IsEnabled = false;
            ShowNotice("正在载入 " + fileName.Text + "…", null);
        }

        private void ShowNotice(string message, string detail)
        {
            noticeText.Text = message;
            notice.ToolTip = detail;
            notice.IsHitTestVisible = detail != null;
            notice.Visibility = Visibility.Visible;
        }

        private void Present(Album collection, int at, BitmapSource bitmap, string error)
        {
            if (closed || album != collection || index != at) return;
            surface.SetFrame(bitmap, bitmap == null ? null : collection.Paths[at]);
            tools.IsEnabled = bitmap != null;
            if (bitmap == null)
            {
                sizeLabel.Text = "读取失败";
                sizeLabel.Visibility = Visibility.Visible;
                ShowNotice("无法读取这张图片" + (album.Paths.Length > 1 ? "，可以继续用方向键切图。" : "。"), error);
                return;
            }
            if (firstFrame) { surface.Fit(); firstFrame = false; }
            notice.Visibility = Visibility.Collapsed;
            sizeLabel.Text = bitmap.PixelWidth + " × " + bitmap.PixelHeight + " px";
            sizeLabel.Visibility = Visibility.Visible;
        }

        private static void MoveOriginal(string source, string destination)
        {
            if (StringComparer.OrdinalIgnoreCase.Equals(source, destination))
                throw new IOException("当前图片已在拣选文件夹中。");
            if (File.Exists(destination) || Directory.Exists(destination))
                throw new IOException("目标中已有同名文件或文件夹，两处内容均已保留。");
            // File.Move also refuses overwrite if the destination appears after the check.
            File.Move(source, destination);
            if (File.Exists(source))
                throw new IOException("目标已创建，但源路径仍存在。请检查两处文件。");
        }

        private async void PickCurrent()
        {
            if (moving || opening || album == null) return;
            if (pickDirectory == null) { ChoosePickFolder(); return; }
            string source = album.Paths[index];
            if (!tools.IsEnabled || surface.DrawnPath != source) return;
            moving = true;
            try
            {
                string destination = Path.Combine(pickDirectory, Path.GetFileName(source));
                await Task.Run(() => MoveOriginal(source, destination));
                SelectAlbum(album.Without(index));
            }
            catch (Exception ex)
            {
                MessageBox.Show(Window, ex.Message + "\n\n源文件：" + source + "\n拣选文件夹：" + pickDirectory,
                    "无法移动图片", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                moving = false;
                if (closeAfterMove) Window.Close();
            }
        }

        private void ChangeZoom(double scale)
        {
            surface.ZoomAt(new Point(surface.ActualWidth / 2, surface.ActualHeight / 2), scale);
        }

        private void KeyDown(object sender, KeyEventArgs e)
        {
            if ((Keyboard.Modifiers == ModifierKeys.Control || Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift)) && e.Key == Key.O)
            {
                if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) ChooseFolder(); else ChooseFiles();
            }
            else if (Keyboard.Modifiers != ModifierKeys.None) return;
            else if (e.Key == Key.F11 || (e.Key == Key.Escape && fullScreen.Active))
            {
                if (!e.IsRepeat) ToggleFullScreen();
            }
            else if (e.Key == Key.Space)
            {
                // Tab-focused buttons keep their standard keyboard activation.
                if (Keyboard.FocusedElement is Button) return;
                e.Handled = true;
                if (!e.IsRepeat) PickCurrent();
                return;
            }
            else if (e.Key == Key.Left) Step(-1);
            else if (e.Key == Key.Right) Step(1);
            else if (tools.IsEnabled && e.Key == Key.F) surface.Fit();
            else if (tools.IsEnabled && (e.Key == Key.D1 || e.Key == Key.NumPad1)) ChangeZoom(1);
            else return;
            e.Handled = true;
        }
    }

    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            var app = new Application();
            var viewer = new Viewer();
            if (args.Length > 0) viewer.Window.Loaded += (s, e) => viewer.OpenInput(args);
            app.Run(viewer.Window);
        }
    }
}
