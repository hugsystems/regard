using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Regard.App.Helpers;
using Regard.App.ViewModels;
using Regard.App.Views.Parts;

namespace Regard.App.Views;

/// <summary>Context menu of an appointment or task, shared by calendar, task list and contact tab. Changes reload the views through <see cref="ActivityChanges"/>.</summary>
public static class ActivityMenus
{
    public static MenuFlyout Build(ActivityRow row, FrameworkElement anchor)
    {
        var menu = new MenuFlyout();

        var complete = new MenuFlyoutItem { Text = L10n.Get("Activity.Menu.Complete"), Icon = new FontIcon { Glyph = "" }, IsEnabled = !row.IsDone };
        complete.Click += async (_, _) => await ActivityDialogs.CompleteAsync(anchor.XamlRoot, row);
        menu.Items.Add(complete);

        var edit = new MenuFlyoutItem { Text = L10n.Get("Activity.Menu.Edit"), Icon = new FontIcon { Glyph = ActivityText.EditGlyph } };
        edit.Click += async (_, _) => await ActivityDialogs.EditAsync(anchor.XamlRoot, row.Id);
        menu.Items.Add(edit);

        var delete = new MenuFlyoutItem { Text = L10n.Get("Activity.Menu.Delete"), Icon = new FontIcon { Glyph = ActivityText.DeleteGlyph } };
        delete.Click += async (_, _) => await ActivityDialogs.DeleteAsync(anchor.XamlRoot, row);
        menu.Items.Add(delete);

        if (row.Contacts.Count == 1)
        {
            menu.Items.Add(new MenuFlyoutSeparator());
            var id = row.Contacts[0].Id;
            var go = new MenuFlyoutItem { Text = L10n.Get("Activity.Menu.GoToContact"), Icon = new FontIcon { Glyph = "" } };
            go.Click += (_, _) => GoToContact(id);
            menu.Items.Add(go);
        }
        else if (row.Contacts.Count > 1)
        {
            menu.Items.Add(new MenuFlyoutSeparator());
            var sub = new MenuFlyoutSubItem { Text = L10n.Get("Activity.Menu.GoToContact"), Icon = new FontIcon { Glyph = "" } };
            foreach (var contact in row.Contacts)
            {
                var id = contact.Id;
                var item = new MenuFlyoutItem { Text = contact.Text };
                item.Click += (_, _) => GoToContact(id);
                sub.Items.Add(item);
            }
            menu.Items.Add(sub);
        }
        return menu;
    }

    /// <summary>Attaches the menu to right click (and the menu key) of the element.</summary>
    public static void Attach(FrameworkElement element, ActivityRow row) => element.ContextFlyout = Build(row, element);

    public static void GoToContact(long contactId) => App.MainWindow?.NavigateToContact(contactId);
}
