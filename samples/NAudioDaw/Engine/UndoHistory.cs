using System;
using System.Collections.Generic;

namespace NAudioDaw.Engine;

/// <summary>The current project, and the ones before and after it to go back or forward to.</summary>
public sealed class UndoHistory(Project project)
{
    private readonly Stack<(string Name, Project Project)> undo = new();
    private readonly Stack<(string Name, Project Project)> redo = new();
    private Project? beforePreview;

    /// <summary>The project as it is now, including a drag that hasn't finished.</summary>
    public Project Current { get; private set; } = project;

    /// <summary>An edit is still being made, such as during a drag.</summary>
    public bool IsPreviewing => beforePreview != null;

    /// <summary>What <see cref="Undo"/> would undo, or null if there is nothing.</summary>
    public string? UndoName => undo.TryPeek(out var step) ? step.Name : null;

    /// <summary>What <see cref="Redo"/> would do again, or null if there is nothing.</summary>
    public string? RedoName => redo.TryPeek(out var step) ? step.Name : null;

    /// <summary>Raised when <see cref="Current"/> changes.</summary>
    public event Action? Changed;

    /// <summary>Makes an edit that can be undone.</summary>
    /// <param name="name">What to call it, such as "Split clip".</param>
    /// <param name="edit">Makes the new project from the old one.</param>
    public void Do(string name, Func<Project, Project> edit)
    {
        Preview(edit);
        Commit(name);
    }

    /// <summary>
    /// Shows an edit while it is still being made, such as during a drag. Each one starts again from
    /// the project as it was before the first, and they are a single step to undo.
    /// </summary>
    public void Preview(Func<Project, Project> edit)
    {
        beforePreview ??= Current;
        Set(edit(beforePreview));
    }

    /// <summary>Finishes what <see cref="Preview"/> began.</summary>
    public void Commit(string name)
    {
        if (beforePreview is { } before && before != Current)
        {
            undo.Push((name, before));
            redo.Clear();
        }
        beforePreview = null;
    }

    /// <summary>Goes back to how things were before <see cref="Preview"/>.</summary>
    public void Cancel()
    {
        if (beforePreview is { } before)
            Set(before);
        beforePreview = null;
    }

    public void Undo() => Step(undo, redo);

    public void Redo() => Step(redo, undo);

    /// <summary>Forgets every step, but keeps the project.</summary>
    public void Clear()
    {
        undo.Clear();
        redo.Clear();
    }

    private void Step(Stack<(string Name, Project Project)> from, Stack<(string Name, Project Project)> to)
    {
        Cancel();
        if (!from.TryPop(out var step))
            return;
        to.Push((step.Name, Current));
        Set(step.Project);
    }

    private void Set(Project project)
    {
        if (ReferenceEquals(project, Current))
            return;
        Current = project;
        Changed?.Invoke();
    }
}
