// Public trust anchors only; no credentials or private signing keys.
namespace LastHarbor {
    internal static class PublicReleaseConfig {
        public const string Owner = "SnowGanter";
        public const string Repo = "last-harbor";
        public const string Tag = "";
        public const string PatchAndServerPublicRsaModulusBase64 = "";
        public const string CleanClientPublicRsaModulusBase64 = "";
        public const string ExpectedTorrentSha256 = "";
        // Optional local developer build only. Published binaries leave this empty.
        public const string DeveloperProjectRoot = "";
    }
}

