namespace Hospital.Billing
{
    /// <summary>
    /// The billing of Hospital (Fork) 3.0.x. Frozen: it has no overrides, so it always uses the base rules.
    /// </summary>
    public sealed class OriginalRuleset : BillingRuleset
    {
        public const string RulesetId = "Original";

        public override string Id => RulesetId;
        public override string LabelKey => "HospitalBillingRuleset_Original";
    }
}
