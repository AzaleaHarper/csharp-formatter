class Router
{
    public void Route(int code)
    {
        switch (code)
        {
            case 200:
                Log("ok");
                Send(code);
                break;
            case 404:
                Log("missing");
                break;
            default:
                Log("error");
                break;
        }
    }

    void Log(string message) { }
    void Send(int code) { }
}
