using WhisperDesk.Transcription.Speakers;

namespace WhisperDesk.Tests;

public sealed class SpeakerSubstanceTests
{
    [Theory]
    [InlineData(1817, 19, 1)]      // 24 Nov Fixed(2): 19 s clears the 15 s cap but is ~1 %
    [InlineData(1065, 15, 1)]      // 20 Nov Auto(0.80)
    [InlineData(815, 804, 2)]
    [InlineData(1000, 100, 2)]     // ~9 %
    [InlineData(30, 1.5, 1)]       // short track: 1.5 s of 31.5 s is under 5 %
    [InlineData(10, 2, 2)]         // 2 s of 12 s is ~17 %
    public void CountSubstantive_RequiresAShareOfTheSpeech(double first, double second, int expected)
    {
        Assert.Equal(expected, SpeakerSubstance.CountSubstantive([first, second]));
    }

    [Fact]
    public void CountSubstantive_NoSpeech_IsZero()
    {
        Assert.Equal(0, SpeakerSubstance.CountSubstantive([]));
    }

    [Fact]
    public void MinClusterWeight_KeepsTheExistingClamp()
    {
        Assert.Equal(1d, SpeakerSubstance.MinClusterWeight(5));
        Assert.Equal(15d, SpeakerSubstance.MinClusterWeight(10_000));
        Assert.Equal(5d, SpeakerSubstance.MinClusterWeight(100));
    }
}
