using OWHudVisualizer.Forms;

namespace OWHudVisualizer;

static class Program
{
    private static Mutex? _singleInstance;

    [STAThread]
    static void Main()
    {
        _singleInstance = new Mutex(true, "OWHudVisualizer_SingleInstance_v1", out bool createdNew);
        if (!createdNew) return;

        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}
