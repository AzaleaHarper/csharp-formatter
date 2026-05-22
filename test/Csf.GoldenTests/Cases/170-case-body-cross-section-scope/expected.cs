public class Classifier
{
    public string Classify(
        int code)
    {
        string label;

        switch (code)
        {
            case 1:
            {
                label
                    = "one";

                return label;
            }
            case 2:
            {
                label
                    = "two";

                return label;
            }
            default:
            {
                return "other";
            }
        }
    }
}
