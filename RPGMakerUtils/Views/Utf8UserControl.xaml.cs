using System;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using RPGMakerUtils.ViewModels;
using Ude;

namespace RPGMakerUtils.Views
{
    public partial class Utf8UserControl : UserControl
    {
        private string openedPath;

        public Utf8UserControl()
        {
            InitializeComponent();
        }

        private void OpenButton_Click(object sender, RoutedEventArgs e)
        {
            var path = ImportViewModel.SelectFile("文本文件 (*.txt)|*.txt", "打开文本文件");
            if (IsEnabled && path != null) OpenTextFile(path);
        }

        internal void OpenTextFile(string path)
        {
            try
            {
                using (var stream = File.OpenRead(path))
                {
                    var detector = new CharsetDetector();
                    detector.Feed(stream);
                    detector.DataEnd();
                    var encoding = detector.Charset == null ? Encoding.UTF8 : Encoding.GetEncoding(detector.Charset);
                    stream.Position = 0;
                    using (var reader = new StreamReader(stream, encoding, true))
                    {
                        string text = reader.ReadToEnd();
                        openedPath = path;
                        InputTextBox.Text = text;
                        PathTextBlock.Text = path;
                        EncodingTextBlock.Text = "读取编码 · " + reader.CurrentEncoding.WebName.ToUpperInvariant();
                    }
                }
                EncodingTextBlock.Visibility = Visibility.Visible;
                SaveButton.IsEnabled = true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "无法打开文本", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            if (!IsEnabled || openedPath == null) return;
            try
            {
                WriteUtf8(openedPath, InputTextBox.Text);
                EncodingTextBlock.Text = "已保存 · UTF-8";
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "无法保存文本", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private static void WriteUtf8(string path, string text)
        {
            string temporary = Path.Combine(Path.GetDirectoryName(path), Path.GetRandomFileName());
            var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            try
            {
                using (output)
                using (var writer = new StreamWriter(output, Encoding.UTF8)) writer.Write(text);
                File.Replace(temporary, path, null);
            }
            finally { File.Delete(temporary); }
        }

        private static string DroppedText(DragEventArgs e)
        {
            var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            return paths != null && paths.Length == 1 && File.Exists(paths[0])
                && string.Equals(Path.GetExtension(paths[0]), ".txt", StringComparison.OrdinalIgnoreCase)
                ? paths[0] : null;
        }

        private void Text_DragOver(object sender, DragEventArgs e)
        {
            if (DroppedText(e) == null) return;
            e.Effects = IsEnabled ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void Text_Drop(object sender, DragEventArgs e)
        {
            string path = DroppedText(e);
            if (path == null) return;
            e.Handled = true;
            if (IsEnabled) OpenTextFile(path);
        }
    }
}
