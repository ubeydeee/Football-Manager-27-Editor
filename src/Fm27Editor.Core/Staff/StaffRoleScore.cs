namespace Fm27Editor.Core.Staff;

/// <summary>
/// How well a staff member suits a backroom job, on the 1-20 attribute scale: the mean of the attributes the job leans on
/// (coaching jobs use the training star ratings, five stars = 20). Used to pick the best free agents for each role; it
/// ranks people within one job and is not the game's own staff rating.
/// </summary>
public static class StaffRoleScore
{
    static readonly TrainingCategory[] Outfield =
    [
        TrainingCategory.DefendingTechnical, TrainingCategory.DefendingTactical, TrainingCategory.PossessionTactical,
        TrainingCategory.PossessionTechnical, TrainingCategory.AttackingTactical, TrainingCategory.AttackingTechnical,
        TrainingCategory.Strength, TrainingCategory.Quickness,
    ];

    /// <summary>The attributes a job is judged on (empty for coaching jobs, which use training stars).</summary>
    public static IReadOnlyList<StaffAttribute> Attributes(int job) => job switch
    {
        20 => [StaffAttribute.TacticalKnowledge, StaffAttribute.JudgingPlayerAbility, StaffAttribute.JudgingPlayerPotential, StaffAttribute.PeopleManagement, StaffAttribute.Motivating, StaffAttribute.Authority],
        60 => [StaffAttribute.JudgingTeamData, StaffAttribute.PresentingData, StaffAttribute.TacticalKnowledge],
        64 => [StaffAttribute.WorkingWithYoungsters, StaffAttribute.JudgingPlayerPotential, StaffAttribute.PeopleManagement],
        12 => [StaffAttribute.Physiotherapy],
        50 => [StaffAttribute.Physiotherapy, StaffAttribute.Physiotherapy, StaffAttribute.PeopleManagement],
        48 => [StaffAttribute.SportsScience],
        40 => [StaffAttribute.SportsScience, StaffAttribute.SportsScience, StaffAttribute.PeopleManagement],
        14 => [StaffAttribute.JudgingPlayerAbility, StaffAttribute.JudgingPlayerPotential],
        44 => [StaffAttribute.JudgingPlayerAbility, StaffAttribute.JudgingPlayerPotential, StaffAttribute.JudgingStaffAbility, StaffAttribute.PeopleManagement],
        58 => [StaffAttribute.JudgingPlayerData, StaffAttribute.PresentingData, StaffAttribute.JudgingPlayerAbility],
        _ => [],
    };

    public static double Score(int job, Func<StaffAttribute, int> value)
    {
        double Stars(params TrainingCategory[] c) => c.Average(x => TrainingRatings.Stars(x, value)) * 4;
        return job switch
        {
            2 => Stars(Outfield),
            22 => Stars(TrainingCategory.SetPieces),
            26 => Stars(TrainingCategory.Strength, TrainingCategory.Quickness),
            34 => Stars(TrainingCategory.GoalkeepingShotStopping, TrainingCategory.GoalkeepingHandlingAndDistribution),
            _ when Attributes(job) is { Count: > 0 } a => a.Average(x => (double)value(x)),
            _ => 0,
        };
    }

    public static double Score(int job, StaffRecord staff) => Score(job, staff.Attribute);

    /// <summary>The role-rating column (the staff profile's role ratings) that matches a job.</summary>
    public static StaffRole? RoleOf(int job) => job switch
    {
        2 => StaffRole.Coach, 20 => StaffRole.AssistantManager, 22 => StaffRole.SetPieceCoach, 26 => StaffRole.FitnessCoach,
        34 => StaffRole.GoalkeepingCoach, 12 or 50 => StaffRole.Physio, 14 or 44 => StaffRole.Scout,
        40 or 48 => StaffRole.SportsScientist, 58 or 60 => StaffRole.DataAnalyst, 64 => StaffRole.HeadOfYouthDevelopment,
        _ => null,
    };

    /// <summary>
    /// True when the job's role is the person's strongest backroom role (ties count): a scout is not made a coach. Manager and
    /// Chairperson ratings are left out of the comparison, so a coach who would also make a manager still counts as a coach.
    /// Unknown role ratings never match.
    /// </summary>
    public static bool SuitsJob(int job, byte[]? roles)
    {
        if (RoleOf(job) is not { } role || roles is null || roles.Length <= (int)role) return false;
        int best = 0;
        for (int i = 0; i < roles.Length; i++)
            if ((StaffRole)i is not (StaffRole.Manager or StaffRole.Chairperson)) best = Math.Max(best, roles[i]);
        return roles[(int)role] >= best;
    }
}
