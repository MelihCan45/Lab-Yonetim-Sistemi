using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using App.ViewModels;
using App.Views;
using App.Database;
using App.Services;

namespace App
{
    public partial class App : Application
    {
        public override void Initialize()
        {
            AvaloniaXamlLoader.Load(this);
        }

        public override void OnFrameworkInitializationCompleted()
        {
            // Veri tabanını ilklendir
            DatabaseHelper.InitializeDatabase();

            // Sunucu yalnızca öğretmen girişinde (TeacherView) başlatılır.
            // Öğrenci bilgisayarında sunucu açılırsa öğrenci, öğretmen yerine
            // kendi bilgisayarını bulup ona bağlanıyordu.

            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                var mainWindow = new MainWindow
                {
                    DataContext = new MainViewModel(), // <-- Düzeltildi: MainViewModel yapıldı
                };

                desktop.MainWindow = mainWindow;
                mainWindow.Show(); // Pencereyi ekranda aç
            }

            base.OnFrameworkInitializationCompleted();
        }
    }
}