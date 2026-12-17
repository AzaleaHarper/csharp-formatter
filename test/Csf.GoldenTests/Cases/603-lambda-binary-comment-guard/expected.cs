public class LambdaBinaryCommentGuard
{
    public void TwoCommentRunStaysAboveItsOperator()
    {
        mediator
            .Send(
                Arg
                    .Is<ResetReconciliationAttemptsCommand>(
                        cmd => cmd.MembershipIds.Count == 2
                            && cmd
                                .MembershipIds
                                .Contains(
                                    PhoneCodeData!
                                        .Id)
                            // Identity is null so that we don't reset attempts
                            // on the identity's account
                            && cmd.CustomerId == null),
                CancellationToken);
    }
}
