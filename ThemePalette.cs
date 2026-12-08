using System.Drawing;
using PrivacyShield.Core.Models;

namespace PrivacyShield;

internal sealed record ThemePalette(
    Color WindowBack,
    Color SidebarBack,
    Color CardBack,
    Color CardBorder,
    Color HeaderText,
    Color BodyText,
    Color MutedText,
    Color Accent,
    Color AccentText,
    Color NavSelectedBack,
    Color NavHoverBack,
    Color SuccessBack,
    Color SuccessText,
    Color WarningBack,
    Color WarningText,
    Color DangerBack,
    Color DangerText,
    Color SecondaryButtonBack,
    Color SecondaryButtonText)
{
    public static ThemePalette ForTheme(ThemePreference preference) => preference switch
    {
        ThemePreference.Dark => Dark,
        _ => Light
    };

    public static ThemePalette Light { get; } = new(
        WindowBack: Color.FromArgb(243, 245, 249),
        SidebarBack: Color.FromArgb(234, 238, 245),
        CardBack: Color.White,
        CardBorder: Color.FromArgb(218, 224, 234),
        HeaderText: Color.FromArgb(20, 30, 48),
        BodyText: Color.FromArgb(40, 52, 70),
        MutedText: Color.FromArgb(95, 108, 128),
        Accent: Color.FromArgb(15, 118, 110),
        AccentText: Color.White,
        NavSelectedBack: Color.FromArgb(214, 232, 230),
        NavHoverBack: Color.FromArgb(224, 229, 238),
        SuccessBack: Color.FromArgb(220, 252, 231),
        SuccessText: Color.FromArgb(22, 101, 52),
        WarningBack: Color.FromArgb(254, 243, 199),
        WarningText: Color.FromArgb(146, 64, 14),
        DangerBack: Color.FromArgb(254, 226, 226),
        DangerText: Color.FromArgb(153, 27, 27),
        SecondaryButtonBack: Color.FromArgb(241, 245, 249),
        SecondaryButtonText: Color.FromArgb(30, 41, 59));

    public static ThemePalette Dark { get; } = new(
        WindowBack: Color.FromArgb(24, 27, 34),
        SidebarBack: Color.FromArgb(30, 34, 43),
        CardBack: Color.FromArgb(37, 42, 52),
        CardBorder: Color.FromArgb(58, 65, 80),
        HeaderText: Color.FromArgb(240, 244, 250),
        BodyText: Color.FromArgb(220, 226, 236),
        MutedText: Color.FromArgb(156, 166, 184),
        Accent: Color.FromArgb(20, 184, 166),
        AccentText: Color.FromArgb(15, 23, 42),
        NavSelectedBack: Color.FromArgb(30, 68, 66),
        NavHoverBack: Color.FromArgb(45, 51, 64),
        SuccessBack: Color.FromArgb(20, 65, 45),
        SuccessText: Color.FromArgb(134, 239, 172),
        WarningBack: Color.FromArgb(78, 52, 18),
        WarningText: Color.FromArgb(253, 224, 71),
        DangerBack: Color.FromArgb(84, 28, 32),
        DangerText: Color.FromArgb(252, 165, 165),
        SecondaryButtonBack: Color.FromArgb(51, 58, 71),
        SecondaryButtonText: Color.FromArgb(230, 236, 245));
}
