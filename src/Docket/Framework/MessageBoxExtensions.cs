using Alder.Avalonia.Controls;

namespace Docket.Framework;

public static class MessageBoxExtensions
{
    extension(MessageBox)
    {
        public static Task<DialogResult> ConfirmAsync(
            string message,
            string title,
            string confirmText,
            MessageBoxStatus status = MessageBoxStatus.Danger
        ) =>
            MessageBox.ShowAsync(
                message,
                new MessageBoxOptions
                {
                    Title = title,
                    Status = status,
                    MaxWidth = 400,
                    Buttons = DialogButtons.OKCancel,
                    PrimaryText = confirmText,
                    ShowCloseButton = true,
                    IsDestructive = true,
                }
            );
    }
}
