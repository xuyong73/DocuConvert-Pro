using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace DocuConvertPro.Services
{
    public class WpfDialogService : IDialogService
    {
        public bool? ShowDialog(object viewModel, object ownerViewModel)
        {
            Window? window = viewModel switch
            {
                ViewModels.ConfigWindowViewModel vm => new Views.ConfigWindow(vm),
                ViewModels.MdConversionFormViewModel vm => new Views.MdConversionForm(vm),
                _ => null
            };

            if (window == null) return null;

            if (ownerViewModel is ViewModels.MainWindowViewModel)
                window.Owner = Application.Current.MainWindow;

            return window.ShowDialog();
        }
    }

    public class WpfFileDialogService : IFileDialogService
    {
        public string? OpenFile(string title, string filter)
        {
            var dialog = new OpenFileDialog { Title = title, Filter = filter };
            return dialog.ShowDialog() == true ? dialog.FileName : null;
        }

        public string? OpenFolder(string title, string initialDirectory = "")
        {
            var dialog = new OpenFolderDialog { Title = title };
            if (!string.IsNullOrEmpty(initialDirectory) && Directory.Exists(initialDirectory))
                dialog.InitialDirectory = initialDirectory;
            return dialog.ShowDialog() == true ? dialog.FolderName : null;
        }
    }
}