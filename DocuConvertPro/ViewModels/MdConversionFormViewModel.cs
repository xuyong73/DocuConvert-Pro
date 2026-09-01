using System.Windows.Input;

namespace DocuConvertPro.ViewModels
{
    public class MdConversionFormViewModel : ViewModelBase
    {
        public string SelectedFormat { get; set => SetField(ref field, value); } = "docx";
        public ICommand ConvertCommand { get; }
        public ICommand CancelCommand { get; }

        public MdConversionFormViewModel()
        {
            ConvertCommand = new RelayCommand(Convert);
            CancelCommand = new RelayCommand(Cancel);
        }

        private void Convert() => OnConvertRequested();
        private void Cancel() => OnCancelRequested();

        public event EventHandler? ConvertRequested;
        public event EventHandler? CancelRequested;
        protected virtual void OnConvertRequested() => ConvertRequested?.Invoke(this, EventArgs.Empty);
        protected virtual void OnCancelRequested() => CancelRequested?.Invoke(this, EventArgs.Empty);
    }
}