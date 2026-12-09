namespace WhisperDesk.Transcription.Speakers;

/// <summary>Pure vector helpers for voice fingerprints: normalization, cosine similarity, and weighted means.</summary>
public static class VoiceMath
{
    /// <summary>Returns a unit-length copy, or null for an empty, non-finite or all-zero vector.</summary>
    public static float[]? Normalize(IReadOnlyList<float> vector)
    {
        ArgumentNullException.ThrowIfNull(vector);
        if (vector.Count == 0)
        {
            return null;
        }

        var sumSquares = 0d;
        foreach (var value in vector)
        {
            if (!float.IsFinite(value))
            {
                return null;
            }

            sumSquares += (double)value * value;
        }

        var norm = Math.Sqrt(sumSquares);
        if (norm < 1e-12)
        {
            return null;
        }

        var result = new float[vector.Count];
        for (var i = 0; i < result.Length; i++)
        {
            result[i] = (float)(vector[i] / norm);
        }

        return result;
    }

    /// <summary>
    /// Cosine similarity in [-1, 1], or null when the vectors cannot be compared (different lengths,
    /// which happens if the embedding model ever changes, or a zero vector).
    /// </summary>
    public static double? CosineSimilarity(IReadOnlyList<float> a, IReadOnlyList<float> b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        if (a.Count == 0 || a.Count != b.Count)
        {
            return null;
        }

        double dot = 0;
        double normA = 0;
        double normB = 0;
        for (var i = 0; i < a.Count; i++)
        {
            dot += (double)a[i] * b[i];
            normA += (double)a[i] * a[i];
            normB += (double)b[i] * b[i];
        }

        if (normA < 1e-24 || normB < 1e-24)
        {
            return null;
        }

        return dot / (Math.Sqrt(normA) * Math.Sqrt(normB));
    }

    /// <summary>
    /// The unit-normalized weighted mean of <paramref name="vectors"/>, with <paramref name="weights"/>
    /// the seconds of speech behind each (a non-positive weight counts as a tiny one so no vector is
    /// ignored outright). Null when there is nothing usable. Vectors whose length differs from the first are skipped.
    /// </summary>
    public static float[]? WeightedCentroid(IReadOnlyList<float[]> vectors, IReadOnlyList<double> weights)
    {
        ArgumentNullException.ThrowIfNull(vectors);
        ArgumentNullException.ThrowIfNull(weights);
        if (vectors.Count != weights.Count)
        {
            throw new ArgumentException("There must be one weight per vector.", nameof(weights));
        }

        if (vectors.Count == 0)
        {
            return null;
        }

        var length = vectors[0].Length;
        var sum = new double[length];
        for (var v = 0; v < vectors.Count; v++)
        {
            if (vectors[v].Length != length)
            {
                continue;
            }

            var weight = Math.Max(weights[v], 0.001);
            for (var i = 0; i < length; i++)
            {
                sum[i] += vectors[v][i] * weight;
            }
        }

        return Normalize(sum.Select(value => (float)value).ToArray());
    }

    /// <summary>
    /// Merges two fingerprints into one: the sample-seconds-weighted average, renormalized to unit
    /// length. When the lengths differ (the embedding model changed) the newer print replaces the old.
    /// </summary>
    public static SpeakerVoiceCentroidMerge Merge(float[] existing, double existingSeconds, float[] added, double addedSeconds)
    {
        ArgumentNullException.ThrowIfNull(existing);
        ArgumentNullException.ThrowIfNull(added);
        if (existing.Length != added.Length)
        {
            return new SpeakerVoiceCentroidMerge(Normalize(added) ?? added, Math.Max(addedSeconds, 0d));
        }

        var merged = WeightedCentroid([existing, added], [existingSeconds, addedSeconds]) ?? Normalize(added) ?? added;
        return new SpeakerVoiceCentroidMerge(merged, Math.Max(existingSeconds, 0d) + Math.Max(addedSeconds, 0d));
    }
}

/// <summary>The result of <see cref="VoiceMath.Merge"/>.</summary>
public readonly record struct SpeakerVoiceCentroidMerge(float[] Embedding, double Seconds);
