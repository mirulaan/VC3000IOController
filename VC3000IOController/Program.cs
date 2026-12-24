namespace VC3000IOController;

internal static class Program
{
    private const string SingleInstanceMutexName = @"Local\VC3000IOController_SingleInstance_8F6D7C3E";

    [STAThread]
    private static void Main()
    {
        using var mutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
        ApplicationConfiguration.Initialize();

        if (!createdNew)
        {
            MessageBox.Show(
                "VC3000 Vision Controller is already running.",
                "VC3000 Vision Controller",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        Application.Run(new MainForm());
        GC.KeepAlive(mutex);
    }
}
