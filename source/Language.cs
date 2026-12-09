using System;
using System.Globalization;

namespace ModeSwitch
{
    internal enum DisplayLanguage { System, Chinese, English }

    internal static partial class L
    {
        private static volatile bool english = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "zh";
        internal static bool English { get { return english; } }
        internal static void Use(DisplayLanguage choice)
        {
            english = choice == DisplayLanguage.English || (choice == DisplayLanguage.System &&
                CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "zh");
        }
        internal static string T(string chinese, string translated) { return english ? translated : chinese; }
    }
}
