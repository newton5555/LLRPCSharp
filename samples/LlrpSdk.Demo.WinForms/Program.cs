namespace LlrpSdk.Demo.WinForms;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        using var form = new DemoForm();
        if (args.Length == 1 && args[0] == "--smoke")
        {
            form.Shown += (_, _) => form.BeginInvoke(new Action(() =>
            {
                try
                {
                    form.VerifyLayout();
                }
                catch (Exception ex)
                {
                    File.WriteAllText(Path.Combine(Path.GetTempPath(), "llrp-winforms-layout-error.txt"), ex.ToString());
                    Environment.ExitCode = 1;
                }
                finally
                {
                    form.Close();
                }
            }));
        }
        else if (args.Length == 4 && args[0] == "--verify-read-only")
        {
            form.Shown += async (_, _) =>
            {
                string result;
                try
                {
                    result = await form.VerifyReadOnlyAsync(args[1], int.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture));
                }
                catch (Exception ex)
                {
                    result = "FAILED " + ex;
                    Environment.ExitCode = 1;
                }
                try
                {
                    File.WriteAllText(args[3], result);
                }
                catch
                {
                    Environment.ExitCode = 1;
                }
                form.Close();
            };
        }
        Application.Run(form);
    }
}
