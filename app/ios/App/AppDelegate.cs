using Foundation;
using Security;
using System.Security.Cryptography;
using UIKit;

namespace Chron.Mobile;

[Register("AppDelegate")]
public sealed class AppDelegate : UIApplicationDelegate
{
}

[Register("SceneDelegate")]
public sealed class SceneDelegate : UIWindowSceneDelegate
{
    private MobileApp? app;
    public override UIWindow? Window { get; set; }

    public override void WillConnect(UIScene scene, UISceneSession session, UISceneConnectionOptions connectionOptions)
    {
        if (scene is not UIWindowScene windowScene) return;
        Window = new UIWindow(windowScene);
        var navigation = new UINavigationController();
        navigation.NavigationBar.PrefersLargeTitles = true;
        navigation.NavigationBar.TintColor = UIColor.FromRGB(23, 103, 79);
        Window.RootViewController = navigation;
        Window.MakeKeyAndVisible();
        Start();

        void Start()
        {
            try
            {
                var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EII-Chron");
                app = new MobileApp(navigation, new JournalStore(directory, protection: new MobileProtection(StorageKey())));
                app.Home();
            }
            catch (Exception)
            {
                navigation.SetViewControllers([new MenuPage("EII-Chron", () =>
                [
                    new MenuGroup("Cuaderno protegido",
                        [new MenuItem("Volver a intentar", "Desbloquea el iPhone para abrir tus datos protegidos.", Start)])
                ])], false);
            }
        }
    }

    private static byte[] StorageKey()
    {
        using var entry = new SecRecord(SecKind.GenericPassword)
        {
            Service = "app.eiichron.mobile.storage",
            Account = "journal"
        };
        using var record = SecKeyChain.QueryAsRecord(entry, out var status);
        if (status == SecStatusCode.Success)
        {
            using var stored = record?.ValueData;
            var key = stored?.ToArray();
            if (key is { Length: 32 }) return key;
            throw new InvalidOperationException("El llavero devolvió una clave inválida.");
        }
        if (status != SecStatusCode.ItemNotFound)
            throw new InvalidOperationException("El llavero está temporalmente bloqueado.");
        var created = RandomNumberGenerator.GetBytes(32);
        using var data = NSData.FromArray(created);
        entry.ValueData = data;
        entry.Accessible = SecAccessible.WhenUnlockedThisDeviceOnly;
        if (SecKeyChain.Add(entry) != SecStatusCode.Success)
            throw new InvalidOperationException("No se pudo proteger el cuaderno en el llavero.");
        return created;
    }
}

internal static class Program
{
    private static void Main(string[] args) => UIApplication.Main(args, null, typeof(AppDelegate));
}
