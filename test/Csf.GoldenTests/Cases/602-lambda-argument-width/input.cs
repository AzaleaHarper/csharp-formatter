public class LambdaArgumentWidth
{
    public void ShortStaysInline()
    {
        Assert.Throws<ValidationException>(() => sut.Act(id));
    }

    public void MidLengthChopsListLambdaFitsOnChoppedLine()
    {
        Assert.ThrowsAsync<ValidationException>(() => sut.CreateManualEnrollmentsEventAsync(newPublicationId));
    }

    public async Task LongChopsListAndWrapsLambda()
    {
        await Assert.ThrowsAsync<ValidationException>(() => sut.CreateManualEnrollmentsEventAsync(newPublicationId, id, cancellationToken));
    }

    public bool ReturnPositionAlsoRespectsWidth()
    {
        return Verify.That(() => repository.EnsureConfigurationEntriesMatchExpectedState(expectedConfigurationSnapshot));
    }
}

public class LambdaBinaryBody
{
    public void PredicateChainChopsUnderTheArrow()
    {
        auditClient.Received(1).Audit(Arg.Is<AuditEvent>(x => x.Acr == null && x.AcrValues == notification.AcrValues && x.Amrs == null && x.ClaimsRequested == null));
    }
}
