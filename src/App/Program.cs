using Avalonia;
using System;

namespace App
{
    internal class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            try
            {
                BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
            }
            catch (Exception ex)
            {
                Console.WriteLine("==================================================");
                Console.WriteLine(">>> UYGULAMA ÇÖKME HATASI: " + ex.Message);
                Console.WriteLine(">>> DETAY: " + ex.ToString());
                Console.WriteLine("==================================================");
            }
        }

        public static AppBuilder BuildAvaloniaApp()
            => AppBuilder.Configure<App>()
                .UsePlatformDetect()
                .WithInterFont()
                .LogToTrace();
    }
}