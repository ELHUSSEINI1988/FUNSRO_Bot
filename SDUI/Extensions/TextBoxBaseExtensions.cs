using System.IO;
using System.Text;
using System.Threading;

namespace System.Windows.Forms;

public static class TextBoxBaseExtensions
{
    /// <summary>
    /// Sync lock object
    /// </summary>
    private static object _lock = new object();

    /// <summary>
    /// Append string to type in the text controls
    /// </summary>
    /// <param name="value">The TextBoxBase</param>
    /// <param name="str">The string to type in the <seealso cref="TextBoxBase"/></param>
    /// <param name="time">The time</param>
    public static void Write(
        this TextBoxBase value,
        string str,
        bool time = true,
        bool writeToFile = false,
        string filePath = ""
    )
    {
        var stringBuilder = new StringBuilder();
        if (time)
            stringBuilder.Append(DateTime.Now.ToString("[HH:mm:ss]\t"));

        stringBuilder.Append(str);
        stringBuilder.Append(Environment.NewLine);

        AppendToControl(value, stringBuilder.ToString());

        if (writeToFile)
        {
            lock (_lock)
            {
                var directory = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                    Directory.CreateDirectory(directory);

                AppendTextToFile(filePath, stringBuilder.ToString());
            }
        }
    }

    /// <summary>
    /// Appends text to a file that may also be written by another bot instance.
    /// </summary>
    /// <remarks>
    /// The stream is opened with <see cref="FileShare.ReadWrite" /> and the write is retried: two bots
    /// that log to the same file (the environment log, or two clients of the same character) would
    /// otherwise throw <see cref="IOException" />. Encoding stays UTF-8 without BOM, like
    /// <see cref="File.AppendText" />.
    /// </remarks>
    /// <param name="filePath">Target file.</param>
    /// <param name="text">Text to append.</param>
    private static void AppendTextToFile(string filePath, string text)
    {
        var bytes = new UTF8Encoding(false).GetBytes(text);

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                using (var stream = new FileStream(filePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
                    stream.Write(bytes, 0, bytes.Length);

                return;
            }
            catch (IOException) when (attempt < 5)
            {
                Thread.Sleep(25 * (attempt + 1));
            }
            catch (UnauthorizedAccessException) when (attempt < 5)
            {
                Thread.Sleep(25 * (attempt + 1));
            }
        }
    }

    /// <summary>
    /// Appends text to the control on the thread that owns its window handle.
    /// </summary>
    /// <remarks>
    /// The UI update is queued with <see cref="Control.BeginInvoke(Delegate)" /> instead of a blocking
    /// <see cref="Control.Invoke(Delegate)" />. Log entries are also written from worker threads that
    /// hold a lock which the UI thread may be waiting for (for example the Item Mall timer reads
    /// <c>VipRepairMall.Status</c> while a background data loader logs inside the same lock). A
    /// blocking Invoke would deadlock those two threads.
    /// </remarks>
    /// <param name="value">Target control.</param>
    /// <param name="text">Text to append.</param>
    public static void AppendToControl(this TextBoxBase value, string text)
    {
        if (value == null || value.IsDisposed)
            return;

        if (!value.IsHandleCreated && !(SynchronizationContext.Current is WindowsFormsSynchronizationContext))
            return;

        if (!value.InvokeRequired)
        {
            value.AppendText(text);
            value.ScrollToCaret();

            return;
        }

        if (!value.IsHandleCreated)
            return;

        try
        {
            value.BeginInvoke(
                new Action(() =>
                {
                    if (value.IsDisposed)
                        return;

                    value.AppendText(text);
                    value.ScrollToCaret();
                })
            );
        }
        catch (ObjectDisposedException)
        {
            // The window is closing.
        }
        catch (InvalidOperationException)
        {
            // The window is closing: the file log already contains the entry.
        }
    }

    /// <summary>
    /// Run action a required thread on controls
    /// </summary>
    /// <param name="target">The target</param>
    /// <param name="action">The action</param>
    public static void RunInUIThread(this Control target, Action action)
    {
        if (target == null || target.IsDisposed || action == null)
            return;

        if (target.InvokeRequired)
        {
            if (!target.IsHandleCreated)
                return;

            target.Invoke(action);

            return;
        }

        action();
    }
}
