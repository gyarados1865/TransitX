namespace TransitX.Tests;

internal static class TestData
{
    public static string Registration(string token, int offset = 0)
    {
        var seed = Convert.ToInt32(token[..6], 16);
        return ((seed + offset) % 900000 + 100000).ToString();
    }
}
