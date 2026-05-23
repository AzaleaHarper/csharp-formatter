using Csf.Domain;

public class C
{
    public string M()
    {
        var docConcat
            = new DocConcat(
                new System.Collections.Generic.List<Doc>());

        Doc doc
            = docConcat;

        return doc
            .ToString();
    }
}
