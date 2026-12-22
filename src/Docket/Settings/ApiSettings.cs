using System.ComponentModel.DataAnnotations;
using Configuration.Writable;

namespace Docket.Settings;

[OptionsModel(Id = nameof(ApiSettings), Version = 1)]
public partial class ApiSettings
{
    [Required]
    public string Url { get; set; } = string.Empty;
}
