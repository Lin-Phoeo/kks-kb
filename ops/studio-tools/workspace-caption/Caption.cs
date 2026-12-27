using System.Reflection;
using System.Runtime.CompilerServices;

[assembly: AssemblyVersion("1.0.0.0")]

namespace KksCaptionDemo
{
    public sealed class Caption
    {
        public int Count = 40;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public string Next()
        {
            Count++;
#if REVISION_3
            return "Studio C / " + Count.ToString();
#elif REVISION_2
            return "Studio B / " + Count.ToString();
#else
            return "Studio A / " + Count.ToString();
#endif
        }
    }
}
