using Fm27Editor.Core.Staff;
using Xunit;

namespace Fm27Editor.Core.Tests;

public class StaffRoleScoreTests
{
    // Expected values worked out by hand from the training-star formula (weights 6/3 or 9, plus Determination,
    // Authority and Motivating ×2; stars = round(sum / 60 × 2) × 0.5) and the job attribute lists.
    [Fact]
    public void Set_piece_coach_with_all_twenties_is_five_stars()
    {
        // (20×3 + 20×6 + 20×2×3) = 300 → 300/60×2 = 10 → 5 stars → 20.
        Assert.Equal(20, StaffRoleScore.Score(22, _ => 20));
    }

    [Fact]
    public void Coach_with_all_tens_is_two_and_a_half_stars()
    {
        // Every outfield category: 10×9 + 10×6 = 150 → 5 → 2.5 stars → 10.
        Assert.Equal(10, StaffRoleScore.Score(2, _ => 10));
    }

    [Fact]
    public void Head_physio_weighs_physiotherapy_twice_and_people_management_once()
    {
        int Value(StaffAttribute a) => a switch { StaffAttribute.Physiotherapy => 17, StaffAttribute.PeopleManagement => 8, _ => 1 };
        Assert.Equal(17, StaffRoleScore.Score(12, Value));
        Assert.Equal(14, StaffRoleScore.Score(50, Value));
    }

    [Fact]
    public void Goalkeeping_coach_ranks_by_goalkeeping_coaching()
    {
        int Good(StaffAttribute a) => a == StaffAttribute.CoachingGoalkeeping ? 20 : 10;
        int Poor(StaffAttribute a) => a == StaffAttribute.CoachingGoalkeeping ? 5 : 10;
        Assert.True(StaffRoleScore.Score(34, Good) > StaffRoleScore.Score(34, Poor));
    }

    [Fact]
    public void Unsupported_job_scores_zero()
    {
        Assert.Equal(0, StaffRoleScore.Score(10, _ => 20));
    }

    // Role order: Manager, AssistantManager, Coach, Physio, Scout, GoalkeepingCoach, FitnessCoach, SetPieceCoach, Chairperson,
    // DirectorOfFootball, HeadOfYouthDevelopment, LoanManager, DataAnalyst, SportsScientist, TechnicalDirector.
    static byte[] Roles(int scout, int coach, int manager = 1)
    {
        var r = Enumerable.Repeat((byte)1, 15).ToArray();
        r[0] = (byte)manager; r[2] = (byte)coach; r[4] = (byte)scout;
        return r;
    }

    [Fact]
    public void A_scout_is_not_a_coach()
    {
        Assert.False(StaffRoleScore.SuitsJob(2, Roles(scout: 15, coach: 8)));
        Assert.True(StaffRoleScore.SuitsJob(14, Roles(scout: 15, coach: 8)));
    }

    [Fact]
    public void Manager_rating_does_not_stop_a_coach()
    {
        Assert.True(StaffRoleScore.SuitsJob(2, Roles(scout: 5, coach: 12, manager: 18)));
    }

    [Fact]
    public void Unknown_roles_never_suit()
    {
        Assert.False(StaffRoleScore.SuitsJob(2, null));
    }
}
