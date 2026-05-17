internal class Router
{
    public void Route(
        int code)
    {
        switch (code)
        {
            case 200:
            {
                Log(
                    "ok");
                Send(
                    code);

                break;
            }
            case 404:
            {
                Log(
                    "missing");

                break;
            }
            default:
            {
                Log(
                    "error");

                break;
            }
        }
    }

    private void Log(
        string message)
    {
    }
    private void Send(
        int code)
    {
    }
}
