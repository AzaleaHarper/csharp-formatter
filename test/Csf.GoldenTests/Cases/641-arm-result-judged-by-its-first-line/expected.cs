namespace Sample;

// A switch arm whose result breaks by its shape (a call whose arguments chop) keeps the
// result on the arm's line while that first line fits in 80 columns, and otherwise puts
// it on the next line one level in, as a one-line result that does not fit goes. Either
// way a lambda in the result lays itself out.
public sealed class Planner
{
    public Edit? Plan(
        Node node,
        Work sequentialWork)
    {
        return node switch
        {
            Statement statement => new Edit(
                documentEditor =>
                    RewriteSequentially(
                        documentEditor,
                        sequentialWork,
                        statement),
                statement),
            AwaitExpression awaitExpressionWithElement =>
                new SequentialEditWithLongerName(
                    documentEditor =>
                        RewriteSequentially(
                            documentEditor,
                            sequentialWork,
                            awaitExpressionWithElement),
                    awaitExpressionWithElement),
            _ => null,
        };
    }
}
