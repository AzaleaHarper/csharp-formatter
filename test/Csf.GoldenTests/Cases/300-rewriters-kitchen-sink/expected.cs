using static System.Math;
using Aliased = System.Object;

namespace Foo
{
#region Public API
    // TODO: rename
    public class Service
    {
        private const int Pi
            = 3;

        private static readonly int Tau
            = 6;

        public int A { get; set; }

        public int Z { get; set; }

        private void Run()
        {
            void Helper() { }

            Helper();
        }
    }
#endregion
}
