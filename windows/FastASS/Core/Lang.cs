using System.Globalization;

namespace FastASS
{
    /// <summary>Два языка: русский и английский. Оба варианта пишутся рядом, на месте использования.</summary>
    public static class L
    {
        public static bool En;

        /// <param name="saved">"ru", "en" или null: тогда язык берётся из Windows.</param>
        public static void Use(string saved) =>
            En = (saved ?? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName) != "ru";

        public static string T(string ru, string en) => En ? en : ru;
    }
}
