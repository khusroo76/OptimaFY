namespace Optify.Modules.Case.Domain;

public class CaseStates
{
    public byte StateId { get; set; }
    public string StateCode { get; set; } = default!;
    public string DisplayNameEn { get; set; } = default!;
    public string DisplayNameAr { get; set; } = default!;
    public bool IsTerminal { get; set; }
    public short DisplayOrder { get; set; }
    public bool IsActive { get; set; } = true;
    public string Level { get; set; } = "CASE";   // 'CASE' | 'SPOKE'
}