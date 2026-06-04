public sealed class Handler(
    IEmailSender emailSender
#if DEV_LOGGING
   ,
    IHostEnvironment hostEnvironment
#endif
)
{
    public void M()
    {
    }
}
