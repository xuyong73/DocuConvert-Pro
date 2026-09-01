using System.Collections.Specialized;
using System.Text;
using System.Windows;
using System.Windows.Input;
using DocuConvertPro.Services;
using DocuConvertPro.ViewModels;

namespace DocuConvertPro.Views
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();

            Loaded += MainWindow_Loaded;
            Unloaded += MainWindow_Unloaded;

            KeyBinding copyKeyBinding = new(
                new RelayCommand(CopySelectedLogs),
                new KeyGesture(Key.C, ModifierKeys.Control));
            LogListBox.InputBindings.Add(copyKeyBinding);
        }

        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.MainWindowViewModel viewModel)
            {
                viewModel.LogMessages.CollectionChanged += LogMessages_CollectionChanged;
            }
        }

        private void MainWindow_Unloaded(object sender, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.MainWindowViewModel viewModel)
            {
                viewModel.LogMessages.CollectionChanged -= LogMessages_CollectionChanged;
            }
        }

        private void LogMessages_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.Action == NotifyCollectionChangedAction.Add && LogListBox.Items.Count > 0)
            {
                LogListBox.ScrollIntoView(LogListBox.Items[^1]);
            }
        }

        // 复制选中的日志到剪贴板
        private void CopySelectedLogs()
        {
            try
            {
                if (LogListBox.SelectedItems.Count > 0)
                {
                    StringBuilder sb = new();
                    foreach (var item in LogListBox.SelectedItems)
                    {
                        if (item is LogMessage logMessage)
                        {
                            sb.AppendLine($"[{logMessage.Timestamp:HH:mm:ss}] {logMessage.LevelString}: {logMessage.Message}");
                        }
                    }

                    try { Clipboard.SetText(sb.ToString()); }
                    catch { }
                }
            }
            catch { }
        }

        private void InputFilePathTextBox_PreviewDragOver(object sender, DragEventArgs e)
        {
            e.Handled = true;
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effects = DragDropEffects.Copy;
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }
        }

        private void InputFilePathTextBox_Drop(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);
                if (files.Length > 0 && DataContext is ViewModels.MainWindowViewModel viewModel)
                {
                    viewModel.InputFilePath = files[0];
                }
            }
        }
    }
}
