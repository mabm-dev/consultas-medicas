using UIKit;

namespace Chron.Mobile;

internal sealed record FormField(string Title, string Value = "", bool Multiline = false);

internal sealed class FormPage(string title, FormField[] fields, Action<string[]> save) : UIViewController
{
    private readonly List<Func<string>> values = [];

    public override void ViewDidLoad()
    {
        base.ViewDidLoad();
        Title = title;
        View!.BackgroundColor = UIColor.SystemGroupedBackground;
        NavigationItem.LargeTitleDisplayMode = UINavigationItemLargeTitleDisplayMode.Never;
        NavigationItem.RightBarButtonItem = new UIBarButtonItem("Guardar", UIBarButtonItemStyle.Done, (_, _) =>
        {
            View.EndEditing(true);
            try
            {
                save(values.Select(value => value().Trim()).ToArray());
                NavigationController?.PopViewController(true);
            }
            catch (Exception ex)
            {
                var error = UIAlertController.Create("Revisa los datos", ex.Message, UIAlertControllerStyle.Alert);
                error.AddAction(UIAlertAction.Create("Aceptar", UIAlertActionStyle.Default, null));
                PresentViewController(error, true, null);
            }
        });
        var scroll = new UIScrollView { TranslatesAutoresizingMaskIntoConstraints = false, KeyboardDismissMode = UIScrollViewKeyboardDismissMode.OnDrag };
        var stack = new UIStackView { Axis = UILayoutConstraintAxis.Vertical, Spacing = 11, TranslatesAutoresizingMaskIntoConstraints = false };
        View.AddSubview(scroll);
        scroll.AddSubview(stack);
        var safe = View.SafeAreaLayoutGuide;
        NSLayoutConstraint.ActivateConstraints([
            scroll.TopAnchor.ConstraintEqualTo(safe.TopAnchor),
            scroll.LeadingAnchor.ConstraintEqualTo(safe.LeadingAnchor),
            scroll.TrailingAnchor.ConstraintEqualTo(safe.TrailingAnchor),
            scroll.BottomAnchor.ConstraintEqualTo(View.KeyboardLayoutGuide.TopAnchor),
            stack.TopAnchor.ConstraintEqualTo(scroll.ContentLayoutGuide.TopAnchor, 18),
            stack.BottomAnchor.ConstraintEqualTo(scroll.ContentLayoutGuide.BottomAnchor, -20),
            stack.LeadingAnchor.ConstraintEqualTo(scroll.ContentLayoutGuide.LeadingAnchor, 20),
            stack.TrailingAnchor.ConstraintEqualTo(scroll.ContentLayoutGuide.TrailingAnchor, -20),
            stack.WidthAnchor.ConstraintEqualTo(scroll.FrameLayoutGuide.WidthAnchor, -40)
        ]);
        foreach (var field in fields)
        {
            stack.AddArrangedSubview(new UILabel { Text = field.Title, Lines = 0, Font = UIFont.GetPreferredFontForTextStyle(UIFontTextStyle.Subheadline) });
            if (field.Multiline)
            {
                var input = new UITextView
                {
                    Text = field.Value, Font = UIFont.GetPreferredFontForTextStyle(UIFontTextStyle.Body),
                    BackgroundColor = UIColor.SecondarySystemGroupedBackground, AccessibilityLabel = field.Title
                };
                input.Layer.CornerRadius = 10;
                input.HeightAnchor.ConstraintEqualTo(128).Active = true;
                stack.AddArrangedSubview(input);
                values.Add(() => input.Text ?? "");
            }
            else
            {
                var input = new UITextField { Text = field.Value, BorderStyle = UITextBorderStyle.RoundedRect, AccessibilityLabel = field.Title };
                input.HeightAnchor.ConstraintGreaterThanOrEqualTo(42).Active = true;
                stack.AddArrangedSubview(input);
                values.Add(() => input.Text ?? "");
            }
        }
    }
}
