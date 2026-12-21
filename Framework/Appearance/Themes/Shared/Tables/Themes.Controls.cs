using System.Windows;

namespace TY.Framework.Appearance.Themes;

public static class ThemeControlBrushes
{
    public static void Inject(ResourceDictionary target, ThemeRoles roles)
    {
        InjectText(target, roles);
        InjectComboBox(target, roles);
        InjectButton(target, roles);
        InjectToggle(target, roles);
        InjectRange(target, roles);
        InjectList(target, roles);
        InjectTree(target, roles);
        InjectSurface(target, roles);
        InjectMenu(target, roles);
        InjectGrid(target, roles);
    }

    private static void InjectText(ResourceDictionary target, ThemeRoles roles)
    {
        ThemeFluentBrushes.Set(target, roles.Field,
            "TextControlBackground");

        ThemeFluentBrushes.Set(target, roles.FieldHover,
            "TextControlBackgroundPointerOver",
            "TextControlBackgroundFocused");

        ThemeFluentBrushes.Set(target, roles.Panel,
            "TextControlBackgroundDisabled");

        ThemeFluentBrushes.Set(target, roles.Text,
            "TextControlForeground",
            "TextControlForegroundPointerOver",
            "TextControlForegroundFocused",
            "TextControlButtonForegroundPointerOver");

        ThemeFluentBrushes.Set(target, roles.Hint,
            "TextControlForegroundDisabled",
            "TextControlPlaceholderForeground",
            "TextControlButtonForeground");

        ThemeFluentBrushes.Set(target, roles.Line,
            "TextControlBorderBrush",
            "TextControlBorderBrushPointerOver",
            "TextControlBorderBrushDisabled",
            "TextControlElevationBorderBrush");

        ThemeFluentBrushes.Set(target, roles.Accent,
            "TextControlBorderBrushFocused",
            "TextControlElevationBorderFocusedBrush",
            "TextControlFocusedBorderBrush");

        ThemeFluentBrushes.Set(target, roles.Selection,
            "TextControlSelectionHighlightColor");
    }

    private static void InjectComboBox(ResourceDictionary target, ThemeRoles roles)
    {
        ThemeFluentBrushes.Set(target, roles.Field,
            "ComboBoxBackground");

        ThemeFluentBrushes.Set(target, roles.FieldHover,
            "ComboBoxBackgroundPointerOver");

        ThemeFluentBrushes.Set(target, roles.FieldPressed,
            "ComboBoxBackgroundPressed");

        ThemeFluentBrushes.Set(target, roles.Panel,
            "ComboBoxBackgroundDisabled");

        ThemeFluentBrushes.Set(target, roles.Text,
            "ComboBoxForeground",
            "ComboBoxForegroundPointerOver",
            "ComboBoxForegroundPressed",
            "ComboBoxForegroundFocused",
            "ComboBoxForegroundFocusedPressed",
            "ComboBoxDropDownForeground",
            "ComboBoxItemForeground",
            "ComboBoxItemForegroundSelected",
            "ComboBoxDropDownGlyphForegroundFocused",
            "ComboBoxDropDownGlyphForegroundFocusedPressed");

        ThemeFluentBrushes.Set(target, roles.Hint,
            "ComboBoxForegroundDisabled",
            "ComboBoxDropDownGlyphForeground",
            "ComboBoxDropDownGlyphForegroundDisabled",
            "ComboBoxEditableDropDownGlyphForeground");

        ThemeFluentBrushes.Set(target, roles.Line,
            "ComboBoxBorderBrush",
            "ComboBoxBorderBrushPointerOver",
            "ComboBoxBorderBrushPressed",
            "ComboBoxBorderBrushDisabled",
            "ComboBoxDropDownBorderBrush");

        ThemeFluentBrushes.Set(target, roles.Accent,
            "ComboBoxBorderBrushFocused",
            "ComboBoxItemPillFillBrush");

        ThemeFluentBrushes.Set(target, roles.Popup,
            "ComboBoxDropDownBackground");

        ThemeFluentBrushes.Set(target, roles.SelectionHover,
            "ComboBoxDropDownBackgroundPointerOver");

        ThemeFluentBrushes.Set(target, roles.Selection,
            "ComboBoxDropDownBackgroundPointerPressed",
            "ComboBoxFocusedDropDownBackgroundPointerPressed",
            "ComboBoxItemBackgroundSelected");
    }

    private static void InjectButton(ResourceDictionary target, ThemeRoles roles)
    {
        ThemeFluentBrushes.Set(target, roles.Field,
            "ButtonBackground",
            "RepeatButtonBackground",
            "ThumbBackground");

        ThemeFluentBrushes.Set(target, roles.FieldHover,
            "ButtonBackgroundPointerOver",
            "RepeatButtonBackgroundPointerOver");

        ThemeFluentBrushes.Set(target, roles.FieldPressed,
            "ButtonBackgroundPressed",
            "RepeatButtonBackgroundPressed");

        ThemeFluentBrushes.Set(target, roles.Panel,
            "ButtonBackgroundDisabled",
            "RepeatButtonBackgroundDisabled",
            "ThumbBackgroundDisabled");

        ThemeFluentBrushes.Set(target, roles.Text,
            "ButtonForeground",
            "ButtonForegroundPointerOver",
            "ButtonForegroundPressed",
            "RepeatButtonForeground",
            "RepeatButtonForegroundPressed");

        ThemeFluentBrushes.Set(target, roles.Hint,
            "ButtonForegroundDisabled",
            "RepeatButtonForegroundDisabled",
            "ThumbRateForeground");

        ThemeFluentBrushes.Set(target, roles.Line,
            "ButtonBorderBrush",
            "ButtonBorderBrushPressed",
            "ButtonBorderBrushDisabled",
            "RepeatButtonBorderBrushPressed",
            "RepeatButtonBorderBrushDisabled");

        ThemeFluentBrushes.Set(target, roles.Accent,
            "ButtonBorderBrushPointerOver",
            "AccentButtonBackground",
            "AccentButtonBorderBrush",
            "AccentButtonBorderBrushPointerOver",
            "AccentButtonBorderBrushPressed",
            "HyperlinkForeground",
            "HyperlinkButtonForeground");

        ThemeFluentBrushes.Set(target, roles.AccentHover,
            "AccentButtonBackgroundPointerOver",
            "HyperlinkForegroundPointerOver",
            "HyperlinkButtonForegroundPointerOver");

        ThemeFluentBrushes.Set(target, roles.AccentPressed,
            "AccentButtonBackgroundPressed",
            "HyperlinkButtonForegroundPressed");

        ThemeFluentBrushes.Set(target, roles.OnAccent,
            "AccentButtonForeground",
            "AccentButtonForegroundPointerOver",
            "AccentButtonForegroundPressed");

        ThemeFluentBrushes.Set(target, roles.Hint,
            "AccentButtonForegroundDisabled",
            "HyperlinkForegroundDisabled",
            "HyperlinkButtonForegroundDisabled");

        ThemeFluentBrushes.Set(target, roles.Panel,
            "AccentButtonBackgroundDisabled",
            "HyperlinkButtonBackgroundDisabled");

        ThemeFluentBrushes.Set(target, roles.SelectionHover,
            "HyperlinkButtonBackgroundPointerOver");

        ThemeFluentBrushes.Set(target, roles.Selection,
            "HyperlinkButtonBackgroundPressed");
    }

    private static void InjectToggle(ResourceDictionary target, ThemeRoles roles)
    {
        ThemeFluentBrushes.Set(target, roles.Field,
            "CheckBoxCheckBackgroundFillUnchecked",
            "RadioButtonOuterEllipseFill");

        ThemeFluentBrushes.Set(target, roles.FieldHover,
            "CheckBoxCheckBackgroundFillUncheckedPointerOver",
            "RadioButtonOuterEllipseFillPointerOver");

        ThemeFluentBrushes.Set(target, roles.FieldPressed,
            "CheckBoxCheckBackgroundFillUncheckedPressed",
            "RadioButtonOuterEllipseFillPressed");

        ThemeFluentBrushes.Set(target, roles.Panel,
            "RadioButtonOuterEllipseFillDisabled",
            "RadioButtonOuterEllipseCheckedFillDisabled",
            "ToggleSwitchFillOffDisabled",
            "ToggleSwitchFillOnDisabled");

        ThemeFluentBrushes.Set(target, roles.Accent,
            "CheckBoxCheckBackgroundFillChecked",
            "CheckBoxCheckBackgroundFillIndeterminate",
            "CheckBoxCheckBackgroundStrokeChecked",
            "CheckBoxCheckBackgroundStrokeCheckedPointerOver",
            "CheckBoxCheckBackgroundStrokeCheckedPressed",
            "CheckBoxCheckBackgroundStrokeIndeterminate",
            "CheckBoxCheckBackgroundStrokeIndeterminatePointerOver",
            "CheckBoxCheckBackgroundStrokeIndeterminatePressed",
            "CheckBoxCheckBackgroundStrokeUncheckedPointerOver",
            "CheckBoxCheckBackgroundStrokeUncheckedPressed",
            "RadioButtonOuterEllipseCheckedFill",
            "RadioButtonOuterEllipseCheckedStroke",
            "RadioButtonOuterEllipseCheckedStrokePointerOver",
            "RadioButtonCheckOuterEllipseCheckedFillPointerOver",
            "RadioButtonCheckOuterEllipseCheckedFillPressed",
            "ToggleSwitchFillOn",
            "ToggleSwitchStrokeOn");

        ThemeFluentBrushes.Set(target, roles.AccentHover,
            "CheckBoxCheckBackgroundFillCheckedPointerOver",
            "CheckBoxCheckBackgroundFillIndeterminatePointerOver",
            "ToggleSwitchFillOnPointerOver",
            "ToggleSwitchStrokeOnPointerOver");

        ThemeFluentBrushes.Set(target, roles.AccentPressed,
            "CheckBoxCheckBackgroundFillCheckedPressed",
            "CheckBoxCheckBackgroundFillIndeterminatePressed");

        ThemeFluentBrushes.Set(target, roles.OnAccent,
            "CheckBoxCheckGlyphForeground",
            "CheckBoxCheckGlyphForegroundPressed",
            "RadioButtonCheckGlyphFill",
            "ToggleSwitchKnobFillOn",
            "ToggleSwitchKnobFillOnPointerOver",
            "ToggleSwitchKnobFillOnPressed");

        ThemeFluentBrushes.Set(target, roles.GlassLine,
            "CheckBoxCheckBackgroundStrokeUnchecked",
            "RadioButtonOuterEllipseStroke",
            "ToggleSwitchStrokeOff");

        ThemeFluentBrushes.Set(target, roles.Line,
            "CheckBoxCheckBackgroundStrokeUncheckedDisabled",
            "RadioButtonOuterEllipseStrokeDisabled",
            "ToggleSwitchStrokeOffDisabled");

        ThemeFluentBrushes.Set(target, roles.StrongLine,
            "RadioButtonOuterEllipseStrokePointerOver",
            "RadioButtonOuterEllipseStrokePressed",
            "ToggleSwitchStrokeOffPointerOver",
            "ToggleSwitchKnobFillOff",
            "ToggleSwitchKnobFillOffPointerOver",
            "ToggleSwitchKnobFillOffPressed");

        ThemeFluentBrushes.Set(target, roles.Text,
            "CheckBoxForegroundUnchecked",
            "RadioButtonForeground",
            "ToggleSwitchContentForeground");

        ThemeFluentBrushes.Set(target, roles.Hint,
            "CheckBoxForegroundUncheckedDisabled",
            "CheckBoxCheckGlyphForegroundDisabled",
            "RadioButtonForegroundDisabled",
            "ToggleSwitchContentForegroundDisabled",
            "ToggleSwitchKnobFillOffDisabled",
            "ToggleSwitchKnobFillOnDisabled");
    }

    private static void InjectRange(ResourceDictionary target, ThemeRoles roles)
    {
        ThemeFluentBrushes.Set(target, roles.Accent,
            "SliderTrackFill",
            "SliderTrackFillPointerOver",
            "ProgressBarForeground",
            "ProgressBarIndicatorAnimatedFill");

        ThemeFluentBrushes.Set(target, roles.OnAccent,
            "SliderThumbBackground",
            "SliderThumbBackgroundPointerOver");

        ThemeFluentBrushes.Set(target, roles.Accent,
            "SliderOuterThumbBackground");

        ThemeFluentBrushes.Set(target, roles.Track,
            "SliderTickBarFill",
            "ProgressBarBackground",
            "ProgressBarIndeterminateBackground",
            "ScrollBarTrackFill",
            "ScrollBarTrackFillPointerOver");

        ThemeFluentBrushes.Set(target, roles.Line,
            "ProgressBarBorderBrush",
            "ProgressBarIndeterminateBorderBrush",
            "ScrollBarTrackStroke");

        ThemeFluentBrushes.Set(target, roles.Thumb,
            "ScrollBarThumbFill");

        ThemeFluentBrushes.Set(target, roles.Hint,
            "ScrollBarButtonArrowForeground");
    }

    private static void InjectList(ResourceDictionary target, ThemeRoles roles)
    {
        ThemeFluentBrushes.Set(target, roles.Text,
            "ListBoxItemForeground",
            "ListBoxItemSelectedForegroundThemeBrush",
            "ListViewItemForeground");

        ThemeFluentBrushes.Set(target, roles.Selection,
            "ListBoxItemSelectedBackgroundThemeBrush",
            "ListBoxItemSelectedBackgroundPointerOverThemeBrush",
            "ListBoxItemSelectedBackgroundPressedThemeBrush",
            "ListBoxItemBackgroundSelectedPressedThemeBrush");

        ThemeFluentBrushes.Set(target, roles.SelectionHover,
            "ListBoxItemUnselectedBackgroundPointerOverThemeBrush",
            "ListViewItemBackgroundPointerOver");

        ThemeFluentBrushes.Set(target, roles.Accent,
            "ListViewItemPillFillBrush");

        ThemeFluentBrushes.Set(target, roles.Region,
            "ListViewBackground");

        ThemeFluentBrushes.Set(target, roles.Line,
            "ListViewBorderBrush");
    }

    private static void InjectTree(ResourceDictionary target, ThemeRoles roles)
    {
        ThemeFluentBrushes.Set(target, roles.Text,
            "TreeViewItemForeground");

        ThemeFluentBrushes.Set(target, roles.SelectionHover,
            "TreeViewItemBackgroundPointerOver");

        ThemeFluentBrushes.Set(target, roles.Selection,
            "TreeViewItemBackgroundSelected");

        ThemeFluentBrushes.Set(target, roles.Accent,
            "TreeViewItemSelectionIndicatorForeground");
    }

    private static void InjectSurface(ResourceDictionary target, ThemeRoles roles)
    {
        ThemeFluentBrushes.Set(target, roles.Popup,
            "FlyoutBackground",
            "ToolTipBackground",
            "ToolTipBackgroundBrush",
            "ContentDialogBackground",
            "ContentDialogTopOverlay",
            "DatePickerPopupBackground",
            "CalendarViewBackground");

        ThemeFluentBrushes.Set(target, roles.Line,
            "FlyoutBorderBrush",
            "ToolTipBorderBrush",
            "ContentDialogBorderBrush",
            "ContentDialogSeparatorBorderBrush",
            "CalendarViewBorderBrush",
            "ExpanderHeaderBorderBrush",
            "ExpanderHeaderDisabledBorderBrush",
            "GroupBoxBorderBrush");

        ThemeFluentBrushes.Set(target, roles.Text,
            "ToolTipForeground",
            "ToolTipForegroundBrush",
            "ContentDialogForeground",
            "CalendarViewForeground",
            "CalendarViewButtonForeground",
            "CalendarViewNavigationButtonForeground",
            "ExpanderHeaderForeground",
            "GroupBoxHeaderForeground");

        ThemeFluentBrushes.Set(target, roles.Hint,
            "ExpanderHeaderDisabledForeground");

        ThemeFluentBrushes.Set(target, roles.Scrim,
            "ContentDialogSmokeFill");

        ThemeFluentBrushes.Set(target, roles.Panel,
            "CardBackground",
            "CardFooterBackground",
            "ExpanderHeaderBackground",
            "GroupBoxBackground");

        ThemeFluentBrushes.Set(target, roles.Region,
            "ExpanderContentBackground");

        ThemeFluentBrushes.Set(target, roles.SelectionHover,
            "CardBackgroundPointerOver",
            "CalendarViewItemBackgroundPointerOver",
            "ExpanderHeaderBorderPointerOverBrush");

        ThemeFluentBrushes.Set(target, roles.Selection,
            "CardBackgroundPressed",
            "CalendarViewSelectedBackground");

        ThemeFluentBrushes.Set(target, roles.Accent,
            "CalendarViewSelectedBorderBrush",
            "CalendarViewTodayBackground");

        ThemeFluentBrushes.Set(target, roles.OnAccent,
            "CalendarViewTodayForeground");

        ThemeFluentBrushes.Set(target, roles.GlassLine,
            "CardBorderBrush",
            "CardBorderBrushPressed");

        ThemeFluentBrushes.Set(target, roles.Text,
            "CardForeground",
            "CardForegroundPointerOver",
            "CardForegroundPressed");

        ThemeFluentBrushes.Set(target, roles.Hint,
            "CardForegroundDisabled");

        ThemeFluentBrushes.Set(target, roles.Panel,
            "CardBackgroundDisabled");

        ThemeFluentBrushes.Set(target, roles.Line,
            "CardBorderBrushDisabled");
    }

    private static void InjectMenu(ResourceDictionary target, ThemeRoles roles)
    {
        ThemeFluentBrushes.Set(target, roles.Popup,
            "ContextMenuBackground",
            "MenuPopupBrush",
            "MenuBarBackground",
            "FrameMenuItemBackground");

        ThemeFluentBrushes.Set(target, roles.Line,
            "ContextMenuBorderBrush",
            "MenuBarItemBorderBrush",
            "FrameMenuItemBorderBrush");

        ThemeFluentBrushes.Set(target, roles.Text,
            "ContextMenuForeground",
            "MenuBarForeground");

        ThemeFluentBrushes.Set(target, roles.Hint,
            "FrameMenuItemForegroundDisabled");

        ThemeFluentBrushes.Set(target, roles.SelectionHover,
            "MenuBarItemBackgroundPointerOver",
            "MenuBarItemBackgroundMousePointer");

        ThemeFluentBrushes.Set(target, roles.Selection,
            "MenuBarItemBackgroundSelected",
            "FrameMenuItemBackgroundSelected");
    }

    private static void InjectGrid(ResourceDictionary target, ThemeRoles roles)
    {
        ThemeFluentBrushes.Set(target, roles.Panel,
            "DataGridColumnHeaderBackground",
            "DataGridHeaderBackground");

        ThemeFluentBrushes.Set(target, roles.SelectionHover,
            "DataGridHeaderBackgroundPointerOver");

        ThemeFluentBrushes.Set(target, roles.Selection,
            "DataGridHeaderBackgroundPressed",
            "DataGridHeaderBackgroundSelected",
            "DataGridRowSelectedBackgroundThemeBrush");

        ThemeFluentBrushes.Set(target, roles.Text,
            "DataGridColumnHeaderForeground",
            "DataGridRowSelectedForegroundThemeBrush");

        ThemeFluentBrushes.Set(target, roles.Hint,
            "DataGridHeaderForegroundDisabled");

        ThemeFluentBrushes.Set(target, roles.Panel,
            "DataGridHeaderBackgroundDisabled");

        ThemeFluentBrushes.Set(target, roles.Line,
            "DataGridHeaderBorderBrush",
            "DataGridHeaderBorderBrushDisabled",
            "DataGridHeaderSeparatorBrush",
            "DataGridColumnFloatingHeaderBorderBrush",
            "DataGridHeaderDropSeparatorBackground");

        ThemeFluentBrushes.Set(target, roles.Accent,
            "DataGridHeaderBorderBrushPointerOver",
            "DataGridHeaderBorderBrushPressed",
            "DataGridHeaderBorderBrushSelected");

        ThemeFluentBrushes.Set(target, roles.Thumb,
            "GridViewColumnHeaderGripperThumbFill");
    }
}
