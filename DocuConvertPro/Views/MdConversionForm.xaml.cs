using System.Windows;
using DocuConvertPro.ViewModels;

namespace DocuConvertPro.Views
{
    public partial class MdConversionForm : Window
    {
        public MdConversionForm(MdConversionFormViewModel viewModel)
        {
            InitializeComponent();
            DataContext = viewModel;

            viewModel.ConvertRequested += (_, _) => { DialogResult = true; Close(); };
            viewModel.CancelRequested += (_, _) => { DialogResult = false; Close(); };
        }
    }
}