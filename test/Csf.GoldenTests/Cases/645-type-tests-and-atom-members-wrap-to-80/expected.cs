namespace Sample;

// A type test (`is`, `as`) too long for its line breaks inside its left operand, the type
// staying after the operator. An initializer member whose value is an atom, too long for
// its line, splits at `=` as a member with a deeper value does, the atom kept whole (wrap
// to 80). Lines that fit are unchanged.
public sealed class Mapper
{
    public Node Find(
        string key,
        Tree tree)
    {
        Options options
            = new()
            {
                SomeVeryLongPropertyNameForTheOption
                    = configuration.SomeVeryLongSettingName,
                Short = configuration.Short,
            };

        var shape
            = new
            {
                SomeVeryLongPropertyNameForTheShape
                    = configuration.SomeVeryLongSettingName,
                Short = 1,
            };

        var test
            = Lookup(
                tree,
                key) is Node;

        var cast
            = Lookup(
                tree,
                key) as Node;

        if (Lookup(
            tree,
            key,
            alphaValue,
            betaValue,
            gammaValue,
            deltaValue,
            epsilonValue) is Leaf)
        {
            return null;
        }

        return Lookup(
            tree,
            key,
            alphaValue,
            betaValue,
            gammaValue,
            deltaValue,
            epsilon) as Node;
    }
}
