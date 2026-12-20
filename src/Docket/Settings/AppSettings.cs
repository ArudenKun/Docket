using Configuration.Writable;

namespace Docket.Settings;

[OptionsModel(Id = nameof(AppSettings), Version = 1, SupportMigration = true)]
public partial class AppSettings { }
