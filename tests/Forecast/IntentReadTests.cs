using System.Collections.Generic;
using Xunit;
using STS2_DamageCharts.Forecast;

// IntentRead must tell "the move has no intents" (no threat) from "couldn't read the intents" (hidden).
public class IntentReadTests
{
    // Shaped like the game's types, read by name: MonsterModel.NextMove -> MoveState.Intents (-> MoveState.Move).
    private sealed class Monster { public object? NextMove { get; set; } }
    private sealed class MoveState
    {
        public IReadOnlyList<object>? Intents { get; set; }
        public object? Move { get; set; }
        public string StateId { get; set; } = "NOTHING_MOVE";
    }
    private sealed class NoIntentsList { }   // a move the game renamed: nothing called Intents / GetIntents
    private sealed class AttackIntent { }

    [Fact]
    public void AMoveWithNoIntentsIsReadAndEmpty()
    {
        // The Battleworn Dummy (Battle Friend V2/V3): new MoveState("NOTHING_MOVE", ...) with no intents.
        var got = IntentRead.Resolve(new Monster { NextMove = new MoveState { Intents = new object[0] } });
        Assert.NotNull(got);
        Assert.Empty(got!);
        Assert.True(IntentRead.Readable(got, alive: true));
    }

    [Fact]
    public void ALivingEnemyWithAnEmptyMoveIsSafeNotHidden()
    {
        var intents = IntentRead.Resolve(new Monster { NextMove = new MoveState { Intents = new object[0] } });
        bool hidden = !IntentRead.Readable(intents, alive: true);
        var r = DamageForecast.Compute(new ForecastInputs(71, 82, 23, 0, hidden, new List<ForecastItem>()));
        Assert.False(r.HasHidden);
        Assert.True(r.IsSafe);
    }

    [Fact]
    public void IntentsAreRead()
    {
        var a = new AttackIntent();
        var got = IntentRead.Resolve(new Monster { NextMove = new MoveState { Intents = new object[] { a } } });
        Assert.Equal(new object[] { a }, got);
    }

    [Fact]
    public void IntentsOnTheWrappedMoveAreRead()
    {
        var a = new AttackIntent();
        var move = new MoveState { Intents = new object[0], Move = new MoveState { Intents = new object[] { a } } };
        Assert.Equal(new object[] { a }, IntentRead.Resolve(new Monster { NextMove = move }));
    }

    [Fact]
    public void AFailedReadStaysHidden()
    {
        Assert.Null(IntentRead.Resolve(null));                                   // no monster
        Assert.Null(IntentRead.Resolve(new Monster()));                          // no move yet
        Assert.Null(IntentRead.Resolve(new Monster { NextMove = new MoveState() }));          // Intents is null
        Assert.Null(IntentRead.Resolve(new Monster { NextMove = new NoIntentsList() }));      // nothing to read
        // The game's placeholder before RollMove: new MoveState() is "UNSET_MOVE" with no intents. Not yet rolled.
        Assert.Null(IntentRead.Resolve(new Monster { NextMove = new MoveState { StateId = "UNSET_MOVE", Intents = new object[0] } }));
        Assert.False(IntentRead.Readable(null, alive: true));

        var r = DamageForecast.Compute(new ForecastInputs(71, 82, 23, 0, !IntentRead.Readable(null, true),
            new List<ForecastItem>()));
        Assert.True(r.HasHidden);
        Assert.False(r.IsSafe);
    }

    [Fact]
    public void ADeadEnemyIsNeverHidden()
    {
        Assert.True(IntentRead.Readable(null, alive: false));
        Assert.True(IntentRead.Readable(new List<object>(), alive: false));
    }
}
