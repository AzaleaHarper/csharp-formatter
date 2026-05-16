public class Classifier
{
    public string Classify(
        int code)
    {
        switch (code)
        {
            case 1:
                string label = "one";

                return label;
            case 2:
                label = "two";

                return label;
            default:
                return "other";
        }
    }
}
