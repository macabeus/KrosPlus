// Generated: fitted to who won some 23,000 matches of bot against bot (logistic regression, analysis of the author).
#nullable disable
namespace KrosPlus.Sim
{
    public static partial class JudgeWeights
    {
        /// <summary>One per Judge.Names, in log-odds of winning.</summary>
        public static readonly double[] Of =
        {
            0.235, // enemy real Dofus -1
            0.370, // enemy real Dofus -2
            0.613, // enemy real Dofus -3
            0.873, // enemy real Dofus -4
            0.143, // enemy hidden Dofus -1
            0.237, // enemy hidden Dofus -2
            0.436, // enemy hidden Dofus -3
            0.700, // enemy hidden Dofus -4
            -0.322, // my real Dofus -1
            -0.433, // my real Dofus -2
            -0.698, // my real Dofus -3
            -1.074, // my real Dofus -4
            0.057, // my fake Dofus -1
            0.069, // my fake Dofus -2
            0.036, // my fake Dofus -3
            -0.106, // my fake Dofus -4
            0.926, // enemy real destroyed
            0.416, // enemy fake destroyed
            -1.070, // my real destroyed
            -0.291, // my fake destroyed
            -0.133, // enemy real shown
            -0.004, // enemy fake shown
            0.241, // my real shown
            0.212, // my fake shown
            0.140, // my minions
            0.011, // my attack
            0.060, // my toughness
            -0.579, // my walls
            0.255, // my range
            0.113, // my wins its fight
            -0.026, // my loses its fight
            0.120, // my trades
            -0.044, // my on a dead row
            -0.056, // my movement
            -0.126, // their minions
            -0.030, // their attack
            -0.055, // their toughness
            0.675, // their walls
            -0.374, // their range
            -0.072, // their wins its fight
            -0.020, // their loses its fight
            -0.089, // their trades
            0.088, // their on a dead row
            0.050, // their movement
            0.093, // my lane to a real next walk
            0.058, // my lane to a real in 2 walks
            0.021, // my lane to a real later
            0.026, // my lane to a real kills next walk
            -0.042, // my lane to a real kills in 2
            -0.086, // my lane to a real kills later
            0.067, // my lane to a hidden next walk
            0.028, // my lane to a hidden in 2 walks
            0.015, // my lane to a hidden later
            -0.103, // my lane to a hidden kills next walk
            -0.004, // my lane to a hidden kills in 2
            0.026, // my lane to a hidden kills later
            0.045, // my lane to a fake next walk
            -0.007, // my lane to a fake in 2 walks
            0.027, // my lane to a fake later
            0.119, // my lane to a fake kills next walk
            -0.049, // my lane to a fake kills in 2
            0.000, // my lane to a fake kills later
            0.080, // my lane, one real down next walk
            0.045, // my lane, one real down in 2 walks
            0.016, // my lane, one real down later
            0.551, // my lane, one real down kills next walk
            0.164, // my lane, one real down kills in 2
            0.077, // my lane, one real down kills later
            -0.115, // their lane to my real next walk
            -0.043, // their lane to my real in 2 walks
            -0.029, // their lane to my real later
            0.226, // their lane to my real kills next walk
            0.060, // their lane to my real kills in 2
            -0.058, // their lane to my real kills later
            0.014, // their lane to my fake next walk
            0.022, // their lane to my fake in 2 walks
            0.019, // their lane to my fake later
            0.062, // their lane to my fake kills next walk
            -0.057, // their lane to my fake kills in 2
            -0.001, // their lane to my fake kills later
            -0.105, // their lane, one real down next walk
            -0.036, // their lane, one real down in 2 walks
            -0.023, // their lane, one real down later
            -0.801, // their lane, one real down kills next walk
            -0.230, // their lane, one real down kills in 2
            -0.105, // their lane, one real down kills later
            0.051, // my hand
            0.054, // my hand's worth
            -0.054, // my hand over 7
            -0.270, // their hand
            0.030, // my reserve
            -0.027, // their reserve
            0.066, // my seeds
            -0.048, // their seeds
            0.157, // my prisms
            -0.133, // their prisms
            -0.058, // my curses
            0.095, // one
        };
    }
}
