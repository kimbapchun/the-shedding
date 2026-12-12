using System;

namespace TheShedding.Interactables
{
    public interface IOpenable
    {
        bool IsOpen { get; }
        event Action<bool> OnToggled;
        void SetOpen(bool open);
    }
}
