// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Roles;
using Robust.Shared.Prototypes;

namespace Content.Shared._Kestrel.Bank;

/// <summary>
/// Weekly salaries by job, and the other numbers the bank uses. The bank reads the one with id
/// "Default" (Resources/Prototypes/_Kestrel/Bank/pay_scale.yml).
/// </summary>
/// <remarks>
/// Each real-life week (Monday 00:00 UTC to the next Monday), a character who works at least one
/// qualifying shift is paid ONE salary: that of the best-paid job they worked that week. It's paid
/// at the end of the shift that earned it. Weeks they didn't play aren't back-paid.
/// </remarks>
[Prototype("kestrelPayScale")]
public sealed partial class KestrelPayScalePrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>What a brand-new character's account starts with.</summary>
    [DataField]
    public int OpeningBalance = 500;

    /// <summary>Minutes on shift in one round (alive, in the body) for it to count toward the week's salary.</summary>
    [DataField]
    public int QualifyingShiftMinutes = 60;

    /// <summary>Weekly salary for any job not listed in <see cref="Salaries"/>.</summary>
    [DataField]
    public int DefaultSalary = 500;

    /// <summary>Weekly salary per job.</summary>
    [DataField]
    public Dictionary<ProtoId<JobPrototype>, int> Salaries = new();

    public int SalaryFor(string? jobId)
    {
        return jobId != null && Salaries.TryGetValue(jobId, out var salary) ? salary : DefaultSalary;
    }
}
