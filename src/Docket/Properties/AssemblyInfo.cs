using Avalonia.Metadata;
using Jeek.Avalonia.Localization;
using ReactiveUI.Primitives.ObservableEvents;

[assembly: XmlnsDefinition("https://github.com/ArudenKun/Docket", "Docket")]
[assembly: XmlnsDefinition("https://github.com/ArudenKun/Docket", "Docket.Views")]
[assembly: XmlnsDefinition("https://github.com/ArudenKun/Docket", "Docket.Views.Pages")]
[assembly: XmlnsDefinition("https://github.com/ArudenKun/Docket", "Docket.Views.Dialogs")]
[assembly: XmlnsDefinition("https://github.com/ArudenKun/Docket", "Docket.ViewModels")]
[assembly: XmlnsDefinition("https://github.com/ArudenKun/Docket", "Docket.ViewModels.Pages")]
[assembly: XmlnsDefinition("https://github.com/ArudenKun/Docket", "Docket.ViewModels.Dialogs")]
[assembly: XmlnsDefinition("https://github.com/ArudenKun/Docket", "Docket.Navigation")]
[assembly: XmlnsDefinition("https://github.com/ArudenKun/Docket", "Docket.Navigation.Regions")]
[assembly: XmlnsPrefix("https://github.com/ArudenKun/Docket", "docket")]

[assembly: GenerateStaticEventObservables(typeof(Localizer))]
