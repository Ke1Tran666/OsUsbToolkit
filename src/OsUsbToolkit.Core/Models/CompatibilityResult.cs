namespace OsUsbToolkit.Core.Models;

public enum CheckStatus
{
    Pass,
    Warning,
    Bypassable,
    Fail
}

public enum CompatibilityVerdict
{
    Optimal,
    CompatibleWithNotes,
    CompatibleWithBypass,
    NotRecommended
}

public class CriterionCheck
{
    public string Criterion { get; set; } = string.Empty;
    public string Required { get; set; } = string.Empty;
    public string Actual { get; set; } = string.Empty;
    public CheckStatus Status { get; set; }
    public string Note { get; set; } = string.Empty;
}

public class CompatibilityResult
{
    public OsProfile Profile { get; set; } = new();
    public CompatibilityVerdict Verdict { get; set; }
    public int Score { get; set; } // 0 - 100
    public List<CriterionCheck> Checks { get; set; } = new();
    public List<string> Recommendations { get; set; } = new();

    public string VerdictLabel => Verdict switch
    {
        CompatibilityVerdict.Optimal => "Phù hợp tối ưu",
        CompatibilityVerdict.CompatibleWithNotes => "Chạy được (có lưu ý)",
        CompatibilityVerdict.CompatibleWithBypass => "Cài được (dùng Bypass)",
        _ => "Không khuyến nghị"
    };

    public string RecommendationsText => Recommendations.Count > 0
        ? string.Join("; ", Recommendations)
        : "Phần cứng đáp ứng tốt tất cả yêu cầu.";
}
