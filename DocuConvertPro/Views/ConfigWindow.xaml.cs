using System.Windows;
using System.Windows.Navigation;
using DocuConvertPro.ViewModels;

namespace DocuConvertPro.Views
{
    public partial class ConfigWindow : Window
    {
        private readonly ConfigWindowViewModel _viewModel;

        public ConfigWindow(ConfigWindowViewModel viewModel)
        {
            InitializeComponent();
            DataContext = viewModel;
            _viewModel = viewModel;

            TokenPasswordBox.Password = viewModel.Token;
            TokenPasswordBox.PasswordChanged += TokenPasswordBox_PasswordChanged;

            viewModel.SaveRequested += (_, _) => { DialogResult = true; Close(); };
            viewModel.CancelRequested += (_, _) => { DialogResult = false; Close(); };
        }

        private void TokenPasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
        {
            _viewModel.Token = TokenPasswordBox.Password;
        }

        private void Hyperlink_RequestNavigate(object sender, RequestNavigateEventArgs e)
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
            e.Handled = true;
        }
    }
}