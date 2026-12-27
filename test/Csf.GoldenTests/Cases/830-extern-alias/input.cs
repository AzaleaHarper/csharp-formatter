// the two libraries share names
extern alias NewLibrary; // the one to use
extern   alias   OldLibrary;

using System;
using Shelf = NewLibrary::Library.Shelf;

namespace Library.Move
{
    extern alias Tools;
    using System.Text;

    public class Mover
    {
        public OldLibrary::Library.Shelf From { get; set; }
        public Shelf To { get; set; }
    }
}
