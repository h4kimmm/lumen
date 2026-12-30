using Lumen.App.Services;
using Lumen.Core.Data;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Lumen.App.Controls;

/// <summary>Tutti i tag, raccolti per categoria. Ogni voce porta alle sue foto.</summary>
public sealed partial class TagsView : UserControl
{
    private const string TagGlyph = "\uE8EC";
    private readonly StackPanel _list = new() { MaxWidth = 560, HorizontalAlignment = HorizontalAlignment.Left, Spacing = 2, Padding = new Thickness(0, 0, 0, 24), XYFocusKeyboardNavigation = XYFocusKeyboardNavigationMode.Enabled };

    public event Action<Tag>? Open, Rename, Delete;
    public event Action<Tag, Category?>? Move;
    public event Action<Tag>? MoveToNew;
    public event Action<Category>? RenameCategory, DeleteCategory;

    public TagsView()
    {
        IsTabStop = false;
        Content = new ScrollViewer { Content = _list, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        AutomationProperties.SetName(this, Texts.Get("Tags"));
    }

    public void Show(IReadOnlyList<Tag> tags, IReadOnlyList<Category> categories)
    {
        _list.Children.Clear();
        foreach (var category in categories)
        {
            var heading = Heading(category.Name);
            heading.ContextFlyout = Menu(("Rename", () => RenameCategory?.Invoke(category)), ("DeleteCategory", () => DeleteCategory?.Invoke(category)));
            _list.Children.Add(heading);
            foreach (var tag in tags.Where(t => t.CategoryId == category.Id)) _list.Children.Add(Row(tag, categories));
        }
        var loose = tags.Where(t => t.CategoryId is null).ToList();
        if (loose.Count > 0 && categories.Count > 0) _list.Children.Add(Heading(Texts.Get("NoCategory")));
        foreach (var tag in loose) _list.Children.Add(Row(tag, categories));
    }

    private static TextBlock Heading(string text)
    {
        var heading = new TextBlock { Text = text, Style = (Style)Application.Current.Resources["DayText"], Margin = new Thickness(10, 16, 0, 6) };
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level2);
        return heading;
    }

    private SidebarRow Row(Tag tag, IReadOnlyList<Category> categories)
    {
        var row = new SidebarRow(TagGlyph, tag.Name, 0, null) { MinWidth = 360 };
        row.SetCount(tag.Count);
        row.Click += (_, _) => Open?.Invoke(tag);
        var menu = Menu(("Rename", () => Rename?.Invoke(tag)));
        var move = new MenuFlyoutSubItem { Text = Texts.Get("Category") };
        foreach (var category in categories.Cast<Category?>().Append(null))
        {
            var item = new ToggleMenuFlyoutItem { Text = category?.Name ?? Texts.Get("NoCategory"), IsChecked = category?.Id == tag.CategoryId };
            item.Click += (_, _) => Move?.Invoke(tag, category);
            move.Items.Add(item);
        }
        move.Items.Add(new MenuFlyoutSeparator());
        var create = new MenuFlyoutItem { Text = Texts.Get("NewCategoryMenu") };
        create.Click += (_, _) => MoveToNew?.Invoke(tag);
        move.Items.Add(create);
        menu.Items.Add(move);
        menu.Items.Add(new MenuFlyoutSeparator());
        var delete = new MenuFlyoutItem { Text = Texts.Get("DeleteTag") };
        delete.Click += (_, _) => Delete?.Invoke(tag);
        menu.Items.Add(delete);
        row.ContextFlyout = menu;
        return row;
    }

    private static MenuFlyout Menu(params (string Text, Action Action)[] items)
    {
        var menu = new MenuFlyout();
        foreach (var (text, action) in items)
        {
            var item = new MenuFlyoutItem { Text = Texts.Get(text) };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        return menu;
    }
}
