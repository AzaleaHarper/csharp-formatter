public class LambdaArgumentWidth
{
    public async Task LongChopsListAndWrapsLambda()
    {
        await Assert.ThrowsAsync<ValidationException>(
            () =>
                sut
                    .CreateExplicitInclusionEventAsync(
                        newApplicationId,
                        id,
                        cancellationToken));
    }

    public void MidLengthChopsListLambdaFitsOnChoppedLine()
    {
        Assert.ThrowsAsync<ValidationException>(
            () => sut.CreateExplicitInclusionEventAsync(newApplicationId));
    }

    public bool ReturnPositionAlsoRespectsWidth()
    {
        return Verify.That(
            () =>
                repository
                    .EnsureConfigurationEntriesMatchExpectedState(
                        expectedConfigurationSnapshot));
    }

    public void ShortStaysInline()
    {
        Assert.Throws<ValidationException>(() => sut.Act(id));
    }
}
