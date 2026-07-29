public class LambdaArgumentWidth
{
    public void ShortStaysInline()
    {
        Assert.Throws<ValidationException>(() => sut.Act(id));
    }

    public void MidLengthChopsListLambdaFitsOnChoppedLine()
    {
        Assert.ThrowsAsync<ValidationException>(() => sut.CreateExplicitInclusionEventAsync(newApplicationId));
    }

    public async Task LongChopsListAndWrapsLambda()
    {
        await Assert.ThrowsAsync<ValidationException>(() => sut.CreateExplicitInclusionEventAsync(newApplicationId, id, cancellationToken));
    }

    public bool ReturnPositionAlsoRespectsWidth()
    {
        return Verify.That(() => repository.EnsureConfigurationEntriesMatchExpectedState(expectedConfigurationSnapshot));
    }
}
