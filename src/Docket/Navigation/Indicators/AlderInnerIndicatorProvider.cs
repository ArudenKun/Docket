// using Alder.Avalonia.Controls;
// using AsyncNavigation;
// using AsyncNavigation.Avalonia;
// using Avalonia;
// using Avalonia.Controls;
// using Avalonia.Layout;
// using Avalonia.Media;
//
// namespace Docket.Navigation.Indicators;
//
// internal sealed class AlderInnerIndicatorProvider : IInnerIndicatorProvider
// {
//     public Control GetErrorIndicator(NavigationContext navigationContext)
//     {
//         return BuildErrorIndicator(navigationContext);
//     }
//
//     public Control GetLoadingIndicator(NavigationContext navigationContext)
//     {
//         return BuildLoadingIndicator(navigationContext);
//     }
//
//     public bool HasErrorIndicator(NavigationContext navigationContext)
//     {
//         return true;
//     }
//
//     public bool HasLoadingIndicator(NavigationContext navigationContext)
//     {
//         return true;
//     }
//
//     private static Control BuildLoadingIndicator(NavigationContext navigationContext)
//     {
//         var innerIndicatorParameters =
//             navigationContext.Parameters.GetOrDefault<InnerIndicatorOptions>();
//         var indicatorTitle = innerIndicatorParameters.Title;
//         var indicatorText = innerIndicatorParameters.Text ?? string.Empty;
//         var isIndicatorTextVisible = !string.IsNullOrWhiteSpace(indicatorText);
//         var heading = new AlderHeading
//         {
//             Text = indicatorTitle,
//             Level = 3,
//             HorizontalAlignment = HorizontalAlignment.Center,
//         };
//         var text = new AlderTextBlock
//         {
//             IsVisible = isIndicatorTextVisible,
//             Text = indicatorText,
//             TextWrapping = TextWrapping.Wrap,
//             TextAlignment = TextAlignment.Center,
//             HorizontalAlignment = HorizontalAlignment.Center,
//         };
//         var bar = new AlderLoader
//         {
//             Variant = AiLoaderVariant.Ring,
//             Size = SpinnerSize.Large,
//             MinWidth = 220,
//             HorizontalAlignment = HorizontalAlignment.Stretch,
//             Margin = new Thickness(0, 4, 0, 4),
//         };
//         var panel = new StackPanel
//         {
//             Orientation = Orientation.Vertical,
//             Spacing = 12,
//             VerticalAlignment = VerticalAlignment.Center,
//         };
//
//         panel.Children.Add(heading);
//         panel.Children.Add(text);
//         panel.Children.Add(bar);
//
//         if (innerIndicatorParameters.Cancel)
//         {
//             var cancelButton = new AlderButton
//             {
//                 Content = "Cancel",
//                 Variant = ButtonVariant.Outline,
//                 Color = ButtonColor.Neutral,
//                 Size = AlderSize.Small,
//                 HorizontalAlignment = HorizontalAlignment.Center,
//             };
//
//             cancelButton.Click += async (_, _) =>
//             {
//                 if (cancelButton.IsPending || navigationContext.IsCompleted)
//                 {
//                     return;
//                 }
//
//                 cancelButton.IsPending = true;
//                 cancelButton.IsEnabled = false;
//                 cancelButton.Content = "Cancelling...";
//
//                 try
//                 {
//                     var completed = await navigationContext.CancelAndWaitAsync();
//                     if (completed)
//                     {
//                         cancelButton.IsPending = false;
//                         cancelButton.IsEnabled = false;
//                         cancelButton.Content = "Cancelled";
//                     }
//                     else
//                     {
//                         cancelButton.IsPending = false;
//                         cancelButton.IsEnabled = true;
//                         cancelButton.Content = "Cancel";
//                     }
//                 }
//                 catch
//                 {
//                     cancelButton.IsPending = false;
//                     cancelButton.IsEnabled = true;
//                     cancelButton.Content = "Cancel";
//                 }
//             };
//
//             panel.Children.Add(cancelButton);
//         }
//
//         return new AlderCard
//         {
//             Content = panel,
//             Padding = new Thickness(24),
//             MinWidth = 320,
//             MaxWidth = 560,
//             HorizontalAlignment = HorizontalAlignment.Center,
//             VerticalAlignment = VerticalAlignment.Center,
//         };
//     }
//
//     private static Control BuildErrorIndicator(NavigationContext navigationContext)
//     {
//         var alert = new AlderAlert
//         {
//             Title = "Navigation failed",
//             Description = $"{navigationContext.ViewName} in {navigationContext.RegionName}",
//             Color = FeedbackColor.Danger,
//             ShowIndicator = true,
//         };
//         var error = new AlderSelectableTextBlock
//         {
//             Text = navigationContext.ToString(),
//             TextWrapping = TextWrapping.Wrap,
//             HorizontalAlignment = HorizontalAlignment.Stretch,
//         };
//         var scrollView = new ScrollViewer { Content = error, MaxHeight = 320 };
//         var panel = new StackPanel
//         {
//             Orientation = Orientation.Vertical,
//             Spacing = 12,
//             VerticalAlignment = VerticalAlignment.Center,
//         };
//
//         panel.Children.Add(alert);
//         panel.Children.Add(scrollView);
//
//         return new AlderCard
//         {
//             Content = panel,
//             Padding = new Thickness(24),
//             MinWidth = 320,
//             MaxWidth = 640,
//             HorizontalAlignment = HorizontalAlignment.Center,
//             VerticalAlignment = VerticalAlignment.Center,
//         };
//     }
// }
