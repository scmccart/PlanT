/**
 * The three release components and the repository facts that are fixed per language.
 */

/** A language that is versioned, tagged, and published on its own. */
export type Language = "dotnet" | "rust" | "typescript";

/** Every language, in the order the tool reports them. */
export const LANGUAGES: readonly Language[] = ["dotnet", "rust", "typescript"];

/** Where one language's release inputs and outputs live. */
export interface LanguageInfo {
  /** The language's folder at the repository root. */
  readonly folder: string;
  /** The prefix of the language's release tags: `<prefix>X.Y.Z`. */
  readonly tagPrefix: string;
  /** The one file in which the language declares its version. */
  readonly declarationFile: string;
  /** The language's changelog, written only by this tool. */
  readonly changelogPath: string;
}

/** The fixed facts for each language. */
export const LANGUAGE_INFO: Readonly<Record<Language, LanguageInfo>> = {
  dotnet: {
    folder: "dotnet",
    tagPrefix: "dotnet-v",
    declarationFile: "dotnet/Directory.Build.props",
    changelogPath: "dotnet/CHANGELOG.md",
  },
  rust: {
    folder: "rust",
    tagPrefix: "rust-v",
    declarationFile: "rust/Cargo.toml",
    changelogPath: "rust/CHANGELOG.md",
  },
  typescript: {
    folder: "typescript",
    tagPrefix: "typescript-v",
    declarationFile: "typescript/package.json",
    changelogPath: "typescript/CHANGELOG.md",
  },
};
