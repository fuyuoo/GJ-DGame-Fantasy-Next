using System;

namespace DGame.SharedGameplay
{
    public sealed class MergeConfiguration
    {
        public string Version { get; }
        public MergeItem Ingredient { get; }
        public MergeItem Result { get; }

        public MergeConfiguration(string version, MergeItem ingredient, MergeItem result)
        {
            if (string.IsNullOrWhiteSpace(version))
                throw new ArgumentException("A configuration version is required.", nameof(version));
            if (ingredient <= MergeItem.Empty || ingredient > MergeItem.B)
                throw new ArgumentOutOfRangeException(nameof(ingredient));
            if (result <= MergeItem.Empty || result > MergeItem.B)
                throw new ArgumentOutOfRangeException(nameof(result));

            Version = version;
            Ingredient = ingredient;
            Result = result;
        }
    }
}
