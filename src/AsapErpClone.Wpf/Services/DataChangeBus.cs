namespace AsapErpClone.Wpf.Services;

public static class DataChangeBus
{
    public static event Action<string>? Changed;

    public static void Publish(string scope)
    {
        if (string.IsNullOrWhiteSpace(scope))
        {
            return;
        }

        Changed?.Invoke(scope);
    }
}
