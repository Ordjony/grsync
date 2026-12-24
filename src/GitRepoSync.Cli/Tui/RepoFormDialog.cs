using Terminal.Gui.App;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace GitRepoSync.Cli.Tui;

/// <summary>
/// What the user entered in a <see cref="RepoFormDialog"/>.
/// </summary>
internal sealed record RepoFormValues(string Path, string? Name, IReadOnlyList<string> Groups, string? Branch);

/// <summary>
/// Asks for a repo's path, name, groups and branch; a field passed as null is left out of the form.
/// </summary>
internal sealed class RepoFormDialog(IApplication app, string title, string? path, string? name, string groups, string branch, bool batch = false)
{
    private const int FieldWidth = 60;

    /// <summary>
    /// Shows the form and returns the entered values, or null when the user cancels.
    /// </summary>
    public RepoFormValues? Run()
    {
        using var dialog = new Dialog { Title = title };
        View? previous = null;

        var pathField = path is null ? null : AddField(dialog, "Path", path, ref previous);
        var nameField = name is null ? null : AddField(dialog, "Name (optional)", name, ref previous);
        var groupsLabel = batch ? "Add groups (space separated; keeps existing groups)" : "Groups (space separated)";
        var branchLabel = batch ? "Set branch (leave blank to keep existing)" : "Branch (optional; other branches are only fetched)";
        var groupsField = AddField(dialog, groupsLabel, groups, ref previous);
        var branchField = AddField(dialog, branchLabel, branch, ref previous);

        dialog.AddButton(new Button { Title = "_Cancel" });
        dialog.AddButton(new Button { Title = "_Ok" });

        app.Run(dialog);

        if (dialog.Result != 1)
        {
            return null;
        }

        return new RepoFormValues(
            pathField?.Text.Trim() ?? string.Empty,
            OptionalText(nameField),
            groupsField.Text.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            OptionalText(branchField));
    }

    private static string? OptionalText(TextField? field) => string.IsNullOrWhiteSpace(field?.Text) ? null : field.Text.Trim();

    private static TextField AddField(Dialog dialog, string label, string value, ref View? previous)
    {
        var labelView = new Label { Text = label, Y = previous is null ? 0 : Pos.Bottom(previous) + 1 };
        var field = new TextField { Text = value, Y = Pos.Bottom(labelView), Width = FieldWidth };

        dialog.Add(labelView, field);
        previous = field;
        return field;
    }
}
