using System.ComponentModel.DataAnnotations;

namespace Pengu.Infrastructure.Database;

/// <summary>
/// Setting that is stored in the database, either edited in the web interface or maintained by the application itself
/// </summary>
public sealed class Setting
{
    #region Properties

    /// <summary>
    /// Name of the setting
    /// </summary>
    [Key]
    public required string Key { get; set; }

    /// <summary>
    /// Value of the setting; the owner of a secret encrypts it before it is stored here
    /// </summary>
    public required string Value { get; set; }

    #endregion // Properties
}