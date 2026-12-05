using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using RPGMakerUtils.ViewModels;
using RPGMakerUtils.Resources;

namespace RPGMakerUtils
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        private readonly MainViewModel _viewModel;

        public MainWindow()
        {
            InitializeComponent();
            Width = Math.Min(Width, SystemParameters.WorkArea.Width);
            Height = Math.Min(Height, SystemParameters.WorkArea.Height);
            _viewModel = (MainViewModel)DataContext;
            this.Loaded += MainWindow_Loaded;
        }

        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            if (!string.IsNullOrEmpty(App.StartupDropPath))
            {
                ImportDroppedPath(App.StartupDropPath, App.StartupJsonSupport);
            }
        }

        internal void ImportDroppedPath(string path, bool jsonSupport)
        {
            if (!_viewModel.IsRunning) FileIOUtils.HandleDropPath(path, jsonSupport);
        }

        private void Window_DragOver(object sender, DragEventArgs e)
        {
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            bool accepted = false;
            if (!_viewModel.IsRunning && files != null && files.Length > 0)
            {
                string path = files[0];
                string extension = Path.GetExtension(path);
                accepted = Directory.Exists(path) || string.Equals(extension, ".exe", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(extension, ".json", StringComparison.OrdinalIgnoreCase);
            }
            e.Effects = accepted ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void Window_Drop(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                string[] droppedPaths = (string[])e.Data.GetData(DataFormats.FileDrop);
                if (droppedPaths != null && droppedPaths.Length > 0)
                {
                    string path = droppedPaths[0];
                    ImportDroppedPath(path, jsonSupport: true);
                }
            }
            e.Handled = true;
        }
    }
}
