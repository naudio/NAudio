using System;
using System.Windows.Input;

namespace NAudioGuitarRig.ViewModels;

public sealed class Command : ICommand
{
    private readonly Action action;

    public Command(Action action)
    {
        this.action = action;
    }

    event EventHandler? ICommand.CanExecuteChanged
    {
        add { }
        remove { }
    }

    public bool CanExecute(object? parameter) => true;

    public void Execute(object? parameter) => action();
}
