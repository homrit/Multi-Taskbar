using System;
using System.Windows;

namespace Win7AeroTaskbar
{
    public class App : Application
    {
        [STAThread]
        public static void Main()
        {
            App app = new App();
            app.ShutdownMode = ShutdownMode.OnMainWindowClose;
            MainWindow window = new MainWindow();
            app.MainWindow = window;
            app.Run(window);
        }
    }
}
