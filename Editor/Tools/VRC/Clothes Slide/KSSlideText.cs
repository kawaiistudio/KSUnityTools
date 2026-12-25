#if UNITY_2022_1_OR_NEWER
namespace KawaiiStudio.VRC.ClothesSlide
{
    /// <summary>What the tool says in its window and in the Console, in the language of Kawaii Studio. The English sentence is the key.</summary>
    internal static class KSSlideText
    {
        internal static string Say(string english, params object[] values)
        {
            string said = KawaiiStudioLocalization.T(english);
            return values.Length == 0 ? said : string.Format(said, values);
        }
    }
}
#endif
