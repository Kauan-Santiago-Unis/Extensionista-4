namespace Aplicativo.Mobile
{
    public partial class AppShell : Shell
    {
        public AppShell(GoogleAuthService authService)
        {
            InitializeComponent();
            MainPageContent.Content = new FleetPage(authService, new Aplicativo.Mobile.Data.Local.LocalDatabase(Path.Combine(FileSystem.AppDataDirectory, "logtrack.db3")));
        }
    }
}
