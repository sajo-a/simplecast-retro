using System.Collections.ObjectModel;
using Terminal.Gui.App;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace RetroPlanner.Ui;

/// <summary>
/// A plain "Open file" dialog in the old DOS style: folders in brackets, then the files
/// that can be imported, then drives. A path can also be typed or pasted. Used instead of
/// the library's file dialog, whose glyphs classic console fonts cannot draw.
/// </summary>
internal static class FilePicker
{
    private static string? _lastFolder;

    private sealed record Entry(string Label, string Path, bool IsFolder);

    public static string? Show(IApplication app, string title, IReadOnlyList<string> extensions)
    {
        string folder = _lastFolder is not null && Directory.Exists(_lastFolder)
            ? _lastFolder
            : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        string? result = null;
        var entries = new List<Entry>();
        var items = new ObservableCollection<string>();

        using var dialog = new Dialog { Title = title, Width = Dim.Percent(80), Height = Dim.Percent(80) };
        var where = new Label { X = 2, Y = 1, Width = Dim.Fill(2), Text = string.Empty };
        var list = new ListView { X = 2, Y = 3, Width = Dim.Fill(2), Height = Dim.Fill(7) };
        list.SetSource(items);
        var types = new Label
        {
            X = 2,
            Y = Pos.AnchorEnd(6),
            Text = $"Showing folders and {string.Join(" ", extensions)} files. Enter or double-click opens.",
        };
        var pathLabel = new Label { X = 2, Y = Pos.AnchorEnd(4), Text = "File name:" };
        var path = new TextField { X = 14, Y = Pos.AnchorEnd(4), Width = Dim.Fill(2), Text = string.Empty };
        var problem = new Label { X = 2, Y = Pos.AnchorEnd(3), Width = Dim.Fill(2), Text = " ", SchemeName = "Error", Visible = false };

        void Load(string target)
        {
            try
            {
                var dir = new DirectoryInfo(target);
                var next = new List<Entry>();
                if (dir.Parent is not null)
                {
                    next.Add(new Entry("[..]", dir.Parent.FullName, true));
                }

                foreach (var d in dir.EnumerateDirectories().Where(Visible).OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase))
                {
                    next.Add(new Entry($"[{d.Name}]", d.FullName, true));
                }

                foreach (var f in dir.EnumerateFiles().Where(Visible)
                             .Where(f => extensions.Contains(f.Extension, StringComparer.OrdinalIgnoreCase))
                             .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
                {
                    next.Add(new Entry($"{f.Name,-48} {Size(f.Length),9}  {f.LastWriteTime:dd MMM yyyy HH:mm}", f.FullName, false));
                }

                foreach (var drive in DriveInfo.GetDrives().Where(d => d.IsReady))
                {
                    next.Add(new Entry($"[-{drive.Name.TrimEnd('\\')}-]", drive.RootDirectory.FullName, true));
                }

                folder = dir.FullName;
                entries = next;
                items.Clear();
                foreach (var e in entries)
                {
                    items.Add(e.Label);
                }

                where.Text = folder;
                list.SelectedItem = entries.Count > 0 ? 0 : null;
                problem.Visible = false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                problem.Text = $"Cannot open {target}: {ex.Message}";
                problem.Visible = true;
            }
        }

        void Choose(string file)
        {
            _lastFolder = System.IO.Path.GetDirectoryName(file);
            result = file;
            app.RequestStop(dialog);
        }

        void OpenSelected()
        {
            if (list.SelectedItem is not int i || i < 0 || i >= entries.Count)
            {
                return;
            }

            var e = entries[i];
            if (e.IsFolder)
            {
                Load(e.Path);
            }
            else
            {
                Choose(e.Path);
            }
        }

        void OpenTyped()
        {
            string text = (path.Text ?? string.Empty).Trim().Trim('"');
            if (text.Length == 0)
            {
                OpenSelected();
                return;
            }

            string full = System.IO.Path.IsPathRooted(text) ? text : System.IO.Path.Combine(folder, text);
            if (Directory.Exists(full))
            {
                path.Text = string.Empty;
                Load(full);
            }
            else if (File.Exists(full))
            {
                Choose(System.IO.Path.GetFullPath(full));
            }
            else
            {
                problem.Text = $"Not found: {full}";
                problem.Visible = true;
            }
        }

        list.Accepting += (_, e) => { e.Handled = true; OpenSelected(); };
        list.ValueChanged += (_, _) =>
        {
            if (list.SelectedItem is int i && i >= 0 && i < entries.Count && !entries[i].IsFolder)
            {
                path.Text = System.IO.Path.GetFileName(entries[i].Path);
            }
        };
        path.Accepting += (_, e) => { e.Handled = true; OpenTyped(); };

        var open = Dialogs.Button("_Open");
        var cancel = Dialogs.Button("_Cancel");
        open.X = 2;
        open.Y = Pos.AnchorEnd(2);
        cancel.X = Pos.Right(open) + 2;
        cancel.Y = Pos.AnchorEnd(2);
        open.Accepting += (_, e) => { e.Handled = true; OpenTyped(); };
        cancel.Accepting += (_, e) => { e.Handled = true; app.RequestStop(dialog); };

        dialog.Add(where, list, types, pathLabel, path, problem, open, cancel);
        Load(folder);
        list.SetFocus();
        app.Run(dialog);
        return result;
    }

    private static bool Visible(FileSystemInfo info) =>
        (info.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0;

    private static string Size(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0.#} KB",
        _ => $"{bytes / (1024.0 * 1024):0.#} MB",
    };
}
