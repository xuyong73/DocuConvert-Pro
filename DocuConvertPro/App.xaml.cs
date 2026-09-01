using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using DocuConvertPro.Services;
using DocuConvertPro.ViewModels;
using DocuConvertPro.Views;

namespace DocuConvertPro
{
    public partial class App : System.Windows.Application
    {
        private ServiceProvider? _serviceProvider;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            var services = new ServiceCollection();
            ConfigureServices(services);

            _serviceProvider = services.BuildServiceProvider();

            var mainWindow = new MainWindow
            {
                DataContext = _serviceProvider.GetRequiredService<MainWindowViewModel>()
            };
            mainWindow.Show();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            if (_serviceProvider is IDisposable disposable)
            {
                try { disposable.Dispose(); }
                catch { }
            }
            base.OnExit(e);
        }

        private static void ConfigureServices(IServiceCollection services)
        {
            services
                .AddSingleton<ILogService, LogService>()
                .AddSingleton<IConfigService, ConfigService>()
                .AddSingleton<IPaddleOCRService, PaddleOCRService>()
                .AddSingleton<IMDConvService, MDConvServices>()
                .AddSingleton<IDialogService, WpfDialogService>()
                .AddSingleton<IFileDialogService, WpfFileDialogService>()
                .AddSingleton<MainWindowViewModel>()
                .AddTransient<ConfigWindowViewModel>()
                .AddTransient<MdConversionFormViewModel>();
        }
    }
}