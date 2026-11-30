using Foundation;
using PhotosUI;
using UIKit;

namespace Chron.Mobile;

internal sealed record MenuItem(string Title, string? Detail = null, Action? Tap = null);
internal sealed record MenuGroup(string? Title, MenuItem[] Items, string? Footer = null);

internal sealed class MenuPage : UITableViewController
{
    private readonly Func<MenuGroup[]> load;
    private MenuGroup[] groups = [];
    private UIDocumentPickerDelegate? pickerDelegate;
    private CameraDelegate? cameraDelegate;
    private PhotosDelegate? photosDelegate;

    internal MenuPage(string title, Func<MenuGroup[]> load) : base(UITableViewStyle.InsetGrouped)
    {
        this.load = load;
        Title = title;
        NavigationItem.LargeTitleDisplayMode = UINavigationItemLargeTitleDisplayMode.Automatic;
    }

    public override void ViewDidLoad()
    {
        base.ViewDidLoad();
        TableView.RowHeight = UITableView.AutomaticDimension;
        TableView.EstimatedRowHeight = 66;
        TableView.BackgroundColor = UIColor.SystemGroupedBackground;
    }

    public override void ViewWillAppear(bool animated)
    {
        base.ViewWillAppear(animated);
        Refresh();
    }

    internal void Refresh()
    {
        groups = load().Where(group => group.Items.Length > 0).ToArray();
        TableView.ReloadData();
    }

    public override nint NumberOfSections(UITableView tableView) => groups.Length;
    public override nint RowsInSection(UITableView tableView, nint section) => groups[(int)section].Items.Length;
    public override string? TitleForHeader(UITableView tableView, nint section) => groups[(int)section].Title;
    public override string? TitleForFooter(UITableView tableView, nint section) => groups[(int)section].Footer;

    public override UITableViewCell GetCell(UITableView tableView, NSIndexPath indexPath)
    {
        var item = groups[indexPath.Section].Items[indexPath.Row];
        var cell = tableView.DequeueReusableCell("entry") ?? new UITableViewCell(UITableViewCellStyle.Default, "entry");
        var configuration = UIListContentConfiguration.SubtitleCellConfiguration;
        configuration.Text = item.Title;
        configuration.SecondaryText = item.Detail;
        configuration.TextProperties.NumberOfLines = 0;
        configuration.SecondaryTextProperties.NumberOfLines = 0;
        configuration.SecondaryTextProperties.Color = UIColor.SecondaryLabel;
        cell.ContentConfiguration = configuration;
        cell.Accessory = item.Tap is null ? UITableViewCellAccessory.None : UITableViewCellAccessory.DisclosureIndicator;
        cell.SelectionStyle = item.Tap is null ? UITableViewCellSelectionStyle.None : UITableViewCellSelectionStyle.Default;
        return cell;
    }

    public override void RowSelected(UITableView tableView, NSIndexPath indexPath)
    {
        tableView.DeselectRow(indexPath, true);
        groups[indexPath.Section].Items[indexPath.Row].Tap?.Invoke();
    }

    internal void Prompt(string title, string message, (string Label, string Value)[] fields, Action<string[]> submit)
    {
        var dialog = UIAlertController.Create(title, message, UIAlertControllerStyle.Alert);
        foreach (var field in fields)
            dialog.AddTextField(input => { input.Placeholder = field.Label; input.Text = field.Value; input.AccessibilityLabel = field.Label; });
        dialog.AddAction(UIAlertAction.Create("Cancelar", UIAlertActionStyle.Cancel, null));
        dialog.AddAction(UIAlertAction.Create("Guardar", UIAlertActionStyle.Default, _ =>
        {
            var values = dialog.TextFields?.Select(input => input.Text?.Trim() ?? "").ToArray() ?? [];
            AfterDismiss(dialog, () => submit(values));
        }));
        PresentViewController(dialog, true, null);
    }

    internal void Confirm(string title, string message, string accept, Action action)
    {
        var dialog = UIAlertController.Create(title, message, UIAlertControllerStyle.Alert);
        dialog.AddAction(UIAlertAction.Create("Cancelar", UIAlertActionStyle.Cancel, null));
        dialog.AddAction(UIAlertAction.Create(accept, UIAlertActionStyle.Default, _ => AfterDismiss(dialog, action)));
        PresentViewController(dialog, true, null);
    }

    internal void Notice(string title, string message)
    {
        var dialog = UIAlertController.Create(title, message, UIAlertControllerStyle.Alert);
        dialog.AddAction(UIAlertAction.Create("Aceptar", UIAlertActionStyle.Default, null));
        PresentViewController(dialog, true, null);
    }

    internal void Pick(UniformTypeIdentifiers.UTType[] types, bool multiple, Action<NSUrl[]> onPick)
    {
        var picker = new UIDocumentPickerViewController(types, false) { AllowsMultipleSelection = multiple };
        pickerDelegate = new Picker(onPick);
        picker.Delegate = pickerDelegate;
        PresentViewController(picker, true, null);
    }

    internal void Camera(Action<UIImage> onPhoto)
    {
        if (!UIImagePickerController.IsSourceTypeAvailable(UIImagePickerControllerSourceType.Camera))
        {
            Notice("Cámara no disponible", "Puedes importar fotos desde Archivos.");
            return;
        }
        var camera = new UIImagePickerController { SourceType = UIImagePickerControllerSourceType.Camera };
        cameraDelegate = new CameraDelegate(onPhoto);
        camera.Delegate = cameraDelegate;
        PresentViewController(camera, true, null);
    }

    internal void Photos(Action<byte[][]> picked)
    {
        using var configuration = new PHPickerConfiguration
        {
            Filter = PHPickerFilter.ImagesFilter, SelectionLimit = 12
        };
        var picker = new PHPickerViewController(configuration);
        photosDelegate = new PhotosDelegate(picked, message => Notice("No se pudieron abrir las fotos", message));
        picker.Delegate = photosDelegate;
        PresentViewController(picker, true, null);
    }

    private sealed class PhotosDelegate(Action<byte[][]> picked, Action<string> failed) : PHPickerViewControllerDelegate
    {
        public override void DidFinishPicking(PHPickerViewController picker, PHPickerResult[] results)
        {
            AfterDismiss(picker, async () =>
            {
                try
                {
                    if (results.Length == 0) return;
                    var files = new List<byte[]>();
                    long total = 0;
                    foreach (var result in results)
                    {
                        using var image = await result.ItemProvider.LoadObjectAsync<UIImage>();
                        using var file = image?.AsJPEG(.92f);
                        if (file is null || file.Length < 1 || file.Length > (nuint)JournalStore.MaxDocumentBytes)
                            throw new InvalidDataException("Una foto supera los 35 MB o no se pudo leer.");
                        total += (long)file.Length;
                        if (total > 70L * 1024 * 1024)
                            throw new InvalidDataException("Las fotos superan los 70 MB. Añade menos páginas por informe.");
                        files.Add(file.ToArray());
                    }
                    picked(files.ToArray());
                }
                catch (Exception ex) { failed(ex.Message); }
            });
        }
    }

    private sealed class Picker(Action<NSUrl[]> onPick) : UIDocumentPickerDelegate
    {
        public override void DidPickDocument(UIDocumentPickerViewController controller, NSUrl[] urls)
        {
            AfterDismiss(controller, () => onPick(urls));
        }
    }

    private sealed class CameraDelegate(Action<UIImage> onPhoto) : UIImagePickerControllerDelegate
    {
        public override void FinishedPickingMedia(UIImagePickerController picker, NSDictionary info)
        {
            var image = info[UIImagePickerController.OriginalImage] as UIImage;
            picker.DismissViewController(true, () => { if (image is not null) onPhoto(image); });
        }
        public override void Canceled(UIImagePickerController picker) => picker.DismissViewController(true, null);
    }

    private static void AfterDismiss(UIViewController controller, Action complete)
    {
        if (controller.PresentingViewController is null) complete();
        else controller.DismissViewController(true, complete);
    }
}
