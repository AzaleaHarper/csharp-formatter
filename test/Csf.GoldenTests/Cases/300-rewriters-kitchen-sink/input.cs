using System.Linq;
using System;
using static System.Math;
using Aliased = System.Object;

namespace Foo
{
    #region Public API
    // todo: rename
    public class Service
    {
        void Run() { Helper(); void Helper() { } }
        public int Z { get; set; }
        public int A { get; set; }
        static readonly int Tau = 6;
        const int Pi = 3;
    }
    #endregion
}
