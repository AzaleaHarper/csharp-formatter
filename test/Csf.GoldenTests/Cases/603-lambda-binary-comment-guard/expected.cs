public class LambdaBinaryCommentGuard
{
    public void TwoCommentRunStaysAboveItsOperator()
    {
        mediator
            .Send(
                Arg
                    .Is<ResetAuthenticationAttemptsCommand>(
                        cmd =>
                            cmd.CredentialIds.Count == 2
                            && cmd
                                .CredentialIds
                                .Contains(
                                    EmailCodeData!.Id)
                            // Identity is null so that we don't reset attempts
                            // on the identity's account
                            && cmd.IdentityId == null),
                CancellationToken);
    }
}
