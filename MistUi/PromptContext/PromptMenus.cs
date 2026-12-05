// Author: AAmistAI
using System.Runtime.InteropServices;
using MistCore.Localisation;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using System.Windows.Media;
using System.Windows.Input;

namespace MistUi.PromptContext;

public static class PromptMenus
{
    private static bool _installed;
    private static readonly DependencyProperty AdditionProperty = DependencyProperty.RegisterAttached(
        "Addition", typeof(Action), typeof(PromptMenus));
    private static readonly DependencyProperty PendingHitProperty = DependencyProperty.RegisterAttached(
        "PendingHit", typeof(WeakReference<DependencyObject>), typeof(PromptMenus));

    private static readonly DependencyProperty PendingPointerProperty = DependencyProperty.RegisterAttached(
        "PendingPointer", typeof(Point?), typeof(PromptMenus));

    private static readonly DependencyProperty SnapshotProperty = DependencyProperty.RegisterAttached(
        "Snapshot", typeof(string), typeof(PromptMenus));

    public static void Install()
    {
        if (_installed) return;
        _installed = true;
        EventManager.RegisterClassHandler(typeof(Window), ContextMenuService.ContextMenuOpeningEvent,
            new ContextMenuEventHandler(OnOpening));
        // Dropdowns and popups have their own presentation root, outside a Window route.
        EventManager.RegisterClassHandler(typeof(UIElement), ContextMenuService.ContextMenuOpeningEvent,
            new ContextMenuEventHandler(OnPopupOpening));
        // WPF creates its default text editor menu itself instead of assigning ContextMenu.
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent,
            new RoutedEventHandler(OnOpened));
    }

    private static void OnPopupOpening(object sender, ContextMenuEventArgs e)
    {
        if (sender is not Visual visual || sender is Window ||
            !ReferenceEquals(PresentationSource.FromVisual(visual)?.RootVisual, sender)) return;
        OnOpening(sender, e);
    }

    private static void OnOpening(object sender, ContextMenuEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source) return;
        var path = PromptContext.Ancestors(source).ToArray();
        foreach (var node in path)
        {
            if (!ContextMenuService.GetIsEnabled(node) ||
                (node is UIElement { IsEnabled: false } or ContentElement { IsEnabled: false } &&
                 !ContextMenuService.GetShowOnDisabled(node))) continue;
            if (ContextMenuService.GetContextMenu(node) is not { } existing) continue;
            RememberHit(existing, source, e);
            return;
        }

        if (PromptContext.IsExcluded(path)) return;
        // Mouse placement does not need the hit element as its anchor. Keep the
        // fallback menu independent of a control that may be disabled while it is open.
        var keyboard = e.CursorLeft < 0;
        var target = keyboard ? path.OfType<FrameworkElement>().FirstOrDefault(n => n.IsEnabled) : null;
        var menu = new ContextMenu
        {
            PlacementTarget = target ?? sender as UIElement,
            Placement = keyboard ? PlacementMode.Bottom : PlacementMode.MousePoint
        };
        RememberHit(menu, source, e);
        e.Handled = true;
        var option = path.OfType<ComboBoxItem>().FirstOrDefault();
        if (option is not null && ItemsControl.ItemsControlFromItemContainer(option) is ComboBox combo)
        {
            // A ContextMenu takes mouse capture from ComboBox. That closes its
            // dropdown, so anchoring to PopupRoot destroys the new menu as well.
            // Snapshot before detaching the option and open from the stable owner.
            menu.SetValue(SnapshotProperty, PromptContext.Describe(source,
                e.CursorLeft >= 0 && source is IInputElement input ? Mouse.GetPosition(input) : null));
            menu.PlacementTarget = combo;
            combo.SetCurrentValue(ComboBox.IsDropDownOpenProperty, false);
            menu.Dispatcher.BeginInvoke(DispatcherPriority.Input, () => menu.IsOpen = true);
        }
        else menu.IsOpen = true;
    }

    private static void OnOpened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu || !ReferenceEquals(e.OriginalSource, menu)) return;
        var source = (DependencyObject?)menu.PlacementTarget;
        if (menu.GetValue(PendingHitProperty) is WeakReference<DependencyObject> hit &&
            hit.TryGetTarget(out var original)) source = original;
        menu.ClearValue(PendingHitProperty);
        var pointer = menu.GetValue(PendingPointerProperty) as Point?;
        menu.ClearValue(PendingPointerProperty);
        if (source is not null && !PromptContext.IsExcluded(PromptContext.Ancestors(source))) Add(menu, source, pointer);
    }

    private static void RememberHit(ContextMenu menu, DependencyObject source, ContextMenuEventArgs e)
    {
        var hit = new WeakReference<DependencyObject>(source);
        menu.SetValue(PendingHitProperty, hit);
        menu.SetValue(PendingPointerProperty, e.CursorLeft >= 0 && source is IInputElement input ? Mouse.GetPosition(input) : null);
        // If a later handler cancels WPF's menu, discard the unused hit.
        menu.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (ReferenceEquals(menu.GetValue(PendingHitProperty), hit))
            {
                menu.ClearValue(PendingHitProperty);
                menu.ClearValue(PendingPointerProperty);
            }
        });
    }

    private static void Add(ContextMenu menu, DependencyObject source, Point? pointer)
    {
        if (menu.ItemsSource is not null) return;
        // WPF's generated text-editor menu is an internal subclass. Its stock
        // style bypasses our implicit ContextMenu style and draws a white popup.
        if (menu.GetType() != typeof(ContextMenu) && menu.GetType().Assembly == typeof(ContextMenu).Assembly)
        {
            if (Application.Current?.TryFindResource(typeof(ContextMenu)) is Style menuStyle)
                menu.Style = menuStyle;
            if (Application.Current?.TryFindResource(typeof(MenuItem)) is Style commandStyle)
                foreach (var command in menu.Items.OfType<MenuItem>()) command.Style = commandStyle;
        }
        (menu.GetValue(AdditionProperty) as Action)?.Invoke();
        // A virtualized row can change between showing the menu and selecting Copy.
        var text = menu.GetValue(SnapshotProperty) as string ?? PromptContext.Describe(source, pointer);
        menu.ClearValue(SnapshotProperty);
        var item = new MenuItem { Header = PromptFields.MenuLabel, IsEnabled = true };
        // The text editor menu's local resources must not make this command look
        // disabled when the textbox has no selection. Copy needs only UI identity.
        if (Application.Current?.TryFindResource(typeof(MenuItem)) is Style itemStyle)
            item.Style = itemStyle;
        var separator = menu.Items.Count > 0 ? new Separator() : null;
        if (separator is not null) menu.Items.Add(separator);
        menu.Items.Add(item);
        menu.SetValue(AdditionProperty, (Action)Cleanup);
        item.Click += (_, _) => Copy(text);
        menu.Closed += Remove;
        void Remove(object sender, RoutedEventArgs e)
        {
            if (!ReferenceEquals(e.OriginalSource, menu)) return;
            menu.Closed -= Remove;
            // Let WPF finish the menu item's click/routing before detaching it.
            menu.Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)Cleanup);
        }
        void Cleanup()
        {
            if (!Equals(menu.GetValue(AdditionProperty), (Action)Cleanup)) return;
            menu.ClearValue(AdditionProperty);
            menu.Closed -= Remove;
            if (menu.ItemsSource is not null) return;
            menu.Items.Remove(item);
            if (separator is not null) menu.Items.Remove(separator);
        }
    }

    public static void Copy(string text)
    {
        try { Clipboard.SetText(text); }
        catch (ExternalException)
        {
            MessageBox.Show(UiText.Get("Common.PromptClipboardUnavailable"), PromptFields.MenuLabel,
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }
}
