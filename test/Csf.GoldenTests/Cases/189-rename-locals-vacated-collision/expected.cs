using Csf.Domain;

public class C
{
    public string M()
    {
        DocConcat docConcat
            = new(
                new System.Collections.Generic.List<Doc>());

        Doc doc
            = docConcat;

        return doc
            .ToString();
    }
}
