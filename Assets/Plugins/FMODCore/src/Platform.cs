#if UNITY_2019_4_OR_NEWER
namespace FMOD
{
    public partial class VERSION
    {
#if (UNITY_IOS || UNITY_IPHONE) && !UNITY_EDITOR
        public const string dll = "__Internal";
#elif UNITY_ANDROID && !UNITY_EDITOR
        public const string dll = "fmod";
#else
        public const string dll = "fmodstudio";
#endif
    }
}
#endif
