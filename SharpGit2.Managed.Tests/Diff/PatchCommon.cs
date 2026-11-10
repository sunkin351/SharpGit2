namespace SharpGit2.Managed.Tests.Diff;

/// <summary>
/// The patch and file contents used by the patch tests.
/// </summary>
internal static class PatchCommon
{
    public const string FileOriginal =
        "hey!\n"
        + "this is some context!\n"
        + "around some lines\n"
        + "that will change\n"
        + "yes it is!\n"
        + "(this line is changed)\n"
        + "and this\n"
        + "is additional context\n"
        + "below it!\n";

    public const string FileChangeMiddle =
        "hey!\n"
        + "this is some context!\n"
        + "around some lines\n"
        + "that will change\n"
        + "yes it is!\n"
        + "(THIS line is changed!)\n"
        + "and this\n"
        + "is additional context\n"
        + "below it!\n";

    public const string PatchOriginalToChangeMiddle =
        "diff --git a/file.txt b/file.txt\n"
        + "index 9432026..cd8fd12 100644\n"
        + "--- a/file.txt\n"
        + "+++ b/file.txt\n"
        + "@@ -3,7 +3,7 @@ this is some context!\n"
        + " around some lines\n"
        + " that will change\n"
        + " yes it is!\n"
        + "-(this line is changed)\n"
        + "+(THIS line is changed!)\n"
        + " and this\n"
        + " is additional context\n"
        + " below it!\n";

    public const string PatchOriginalToChangeMiddleNocontext =
        "diff --git a/file.txt b/file.txt\n"
        + "index 9432026..cd8fd12 100644\n"
        + "--- a/file.txt\n"
        + "+++ b/file.txt\n"
        + "@@ -6 +6 @@ yes it is!\n"
        + "-(this line is changed)\n"
        + "+(THIS line is changed!)\n";

    public const string FileChangeFirstline =
        "hey, change in head!\n"
        + "this is some context!\n"
        + "around some lines\n"
        + "that will change\n"
        + "yes it is!\n"
        + "(this line is changed)\n"
        + "and this\n"
        + "is additional context\n"
        + "below it!\n";

    public const string PatchOriginalToChangeFirstline =
        "diff --git a/file.txt b/file.txt\n"
        + "index 9432026..c81df1d 100644\n"
        + "--- a/file.txt\n"
        + "+++ b/file.txt\n"
        + "@@ -1,4 +1,4 @@\n"
        + "-hey!\n"
        + "+hey, change in head!\n"
        + " this is some context!\n"
        + " around some lines\n"
        + " that will change\n";

    public const string FileChangeLastline =
        "hey!\n"
        + "this is some context!\n"
        + "around some lines\n"
        + "that will change\n"
        + "yes it is!\n"
        + "(this line is changed)\n"
        + "and this\n"
        + "is additional context\n"
        + "change to the last line.\n";

    public const string PatchOriginalToChangeLastline =
        "diff --git a/file.txt b/file.txt\n"
        + "index 9432026..f70db1c 100644\n"
        + "--- a/file.txt\n"
        + "+++ b/file.txt\n"
        + "@@ -6,4 +6,4 @@ yes it is!\n"
        + " (this line is changed)\n"
        + " and this\n"
        + " is additional context\n"
        + "-below it!\n"
        + "+change to the last line.\n";

    public const string FileChangeMiddleShrink =
        "hey!\n"
        + "i've changed a lot, but left the line\n"
        + "below it!\n";

    public const string PatchOriginalToChangeMiddleShrink =
        "diff --git a/file.txt b/file.txt\n"
        + "index 9432026..629cd35 100644\n"
        + "--- a/file.txt\n"
        + "+++ b/file.txt\n"
        + "@@ -1,9 +1,3 @@\n"
        + " hey!\n"
        + "-this is some context!\n"
        + "-around some lines\n"
        + "-that will change\n"
        + "-yes it is!\n"
        + "-(this line is changed)\n"
        + "-and this\n"
        + "-is additional context\n"
        + "+i've changed a lot, but left the line\n"
        + " below it!\n";

    public const string PatchOriginalToMiddleShrinkNocontext =
        "diff --git a/file.txt b/file.txt\n"
        + "index 9432026..629cd35 100644\n"
        + "--- a/file.txt\n"
        + "+++ b/file.txt\n"
        + "@@ -2,7 +2 @@ hey!\n"
        + "-this is some context!\n"
        + "-around some lines\n"
        + "-that will change\n"
        + "-yes it is!\n"
        + "-(this line is changed)\n"
        + "-and this\n"
        + "-is additional context\n"
        + "+i've changed a lot, but left the line\n";

    public const string FileChangeMiddleGrow =
        "hey!\n"
        + "this is some context!\n"
        + "around some lines\n"
        + "that will change\n"
        + "yes it is!\n"
        + "this line is changed\n"
        + "and this line is added\n"
        + "so is this\n"
        + "(this too)\n"
        + "whee...\n"
        + "and this\n"
        + "is additional context\n"
        + "below it!\n";

    public const string PatchOriginalToChangeMiddleGrow =
        "diff --git a/file.txt b/file.txt\n"
        + "index 9432026..207ebca 100644\n"
        + "--- a/file.txt\n"
        + "+++ b/file.txt\n"
        + "@@ -3,7 +3,11 @@ this is some context!\n"
        + " around some lines\n"
        + " that will change\n"
        + " yes it is!\n"
        + "-(this line is changed)\n"
        + "+this line is changed\n"
        + "+and this line is added\n"
        + "+so is this\n"
        + "+(this too)\n"
        + "+whee...\n"
        + " and this\n"
        + " is additional context\n"
        + " below it!\n";

    public const string PatchOriginalToMiddleGrowNocontext =
        "diff --git a/file.txt b/file.txt\n"
        + "index 9432026..207ebca 100644\n"
        + "--- a/file.txt\n"
        + "+++ b/file.txt\n"
        + "@@ -6 +6,5 @@ yes it is!\n"
        + "-(this line is changed)\n"
        + "+this line is changed\n"
        + "+and this line is added\n"
        + "+so is this\n"
        + "+(this too)\n"
        + "+whee...\n";

    public const string FilePrepend =
        "insert at front\n"
        + "hey!\n"
        + "this is some context!\n"
        + "around some lines\n"
        + "that will change\n"
        + "yes it is!\n"
        + "(this line is changed)\n"
        + "and this\n"
        + "is additional context\n"
        + "below it!\n";

    public const string PatchOriginalToPrepend =
        "diff --git a/file.txt b/file.txt\n"
        + "index 9432026..0f39b9a 100644\n"
        + "--- a/file.txt\n"
        + "+++ b/file.txt\n"
        + "@@ -1,3 +1,4 @@\n"
        + "+insert at front\n"
        + " hey!\n"
        + " this is some context!\n"
        + " around some lines\n";

    public const string PatchOriginalToPrependNocontext =
        "diff --git a/file.txt b/file.txt\n"
        + "index 9432026..0f39b9a 100644\n"
        + "--- a/file.txt\n"
        + "+++ b/file.txt\n"
        + "@@ -0,0 +1 @@\n"
        + "+insert at front\n";

    public const string FilePrependAndChange =
        "insert at front\n"
        + "hey!\n"
        + "this is some context!\n"
        + "around some lines\n"
        + "that will change\n"
        + "yes it is!\n"
        + "(THIS line is changed!)\n"
        + "and this\n"
        + "is additional context\n"
        + "below it!\n";

    public const string PatchOriginalToPrependAndChange =
        "diff --git a/file.txt b/file.txt\n"
        + "index 9432026..f73c8bb 100644\n"
        + "--- a/file.txt\n"
        + "+++ b/file.txt\n"
        + "@@ -1,9 +1,10 @@\n"
        + "+insert at front\n"
        + " hey!\n"
        + " this is some context!\n"
        + " around some lines\n"
        + " that will change\n"
        + " yes it is!\n"
        + "-(this line is changed)\n"
        + "+(THIS line is changed!)\n"
        + " and this\n"
        + " is additional context\n"
        + " below it!\n";

    public const string PatchOriginalToPrependAndChangeNocontext =
        "diff --git a/file.txt b/file.txt\n"
        + "index 9432026..f73c8bb 100644\n"
        + "--- a/file.txt\n"
        + "+++ b/file.txt\n"
        + "@@ -0,0 +1 @@\n"
        + "+insert at front\n"
        + "@@ -6 +7 @@ yes it is!\n"
        + "-(this line is changed)\n"
        + "+(THIS line is changed!)\n";

    public const string FileChangeMiddleAndLastline =
        "hey!\n"
        + "this is some context!\n"
        + "around some lines\n"
        + "that will change\n"
        + "yes it is!\n"
        + "(THIS line is changed!)\n"
        + "and this\n"
        + "is additional context\n"
        + "BELOW it! - (THIS line is changed!)";

    public const string PatchOriginalToChangeMiddleAndLastlineNocontext =
        "diff --git a/file.txt b/file.txt\n"
        + "index 9432026..e05d36c 100644\n"
        + "--- a/file.txt\n"
        + "+++ b/file.txt\n"
        + "@@ -6 +6 @@ yes it is!\n"
        + "-(this line is changed)\n"
        + "+(THIS line is changed!)\n"
        + "@@ -9 +9 @@ is additional context\n"
        + "-below it!\n"
        + "+BELOW it! - (THIS line is changed!)\n"
        + "\\ No newline at end of file\n";

    public const string FileDeleteAndChange =
        "this is some context!\n"
        + "around some lines\n"
        + "that will change\n"
        + "yes it is!\n"
        + "(THIS line is changed!)\n"
        + "and this\n"
        + "is additional context\n"
        + "below it!\n";

    public const string PatchOriginalToDeleteAndChange =
        "diff --git a/file.txt b/file.txt\n"
        + "index 9432026..1e2dfa6 100644\n"
        + "--- a/file.txt\n"
        + "+++ b/file.txt\n"
        + "@@ -1,9 +1,8 @@\n"
        + "-hey!\n"
        + " this is some context!\n"
        + " around some lines\n"
        + " that will change\n"
        + " yes it is!\n"
        + "-(this line is changed)\n"
        + "+(THIS line is changed!)\n"
        + " and this\n"
        + " is additional context\n"
        + " below it!\n";

    public const string PatchOriginalToDeleteAndChangeNocontext =
        "diff --git a/file.txt b/file.txt\n"
        + "index 9432026..1e2dfa6 100644\n"
        + "--- a/file.txt\n"
        + "+++ b/file.txt\n"
        + "@@ -1 +0,0 @@\n"
        + "-hey!\n"
        + "@@ -6 +5 @@ yes it is!\n"
        + "-(this line is changed)\n"
        + "+(THIS line is changed!)\n";

    public const string FileDeleteFirstline =
        "this is some context!\n"
        + "around some lines\n"
        + "that will change\n"
        + "yes it is!\n"
        + "(this line is changed)\n"
        + "and this\n"
        + "is additional context\n"
        + "below it!\n";

    public const string PatchOriginalToDeleteFirstline =
        "diff --git a/file.txt b/file.txt\n"
        + "index 9432026..f31fa13 100644\n"
        + "--- a/file.txt\n"
        + "+++ b/file.txt\n"
        + "@@ -1,4 +1,3 @@\n"
        + "-hey!\n"
        + " this is some context!\n"
        + " around some lines\n"
        + " that will change\n";

    public const string FileAppend =
        "hey!\n"
        + "this is some context!\n"
        + "around some lines\n"
        + "that will change\n"
        + "yes it is!\n"
        + "(this line is changed)\n"
        + "and this\n"
        + "is additional context\n"
        + "below it!\n"
        + "insert at end\n";

    public const string PatchOriginalToAppend =
        "diff --git a/file.txt b/file.txt\n"
        + "index 9432026..72788bb 100644\n"
        + "--- a/file.txt\n"
        + "+++ b/file.txt\n"
        + "@@ -7,3 +7,4 @@ yes it is!\n"
        + " and this\n"
        + " is additional context\n"
        + " below it!\n"
        + "+insert at end\n";

    public const string PatchOriginalToAppendNocontext =
        "diff --git a/file.txt b/file.txt\n"
        + "index 9432026..72788bb 100644\n"
        + "--- a/file.txt\n"
        + "+++ b/file.txt\n"
        + "@@ -9,0 +10 @@ below it!\n"
        + "+insert at end\n";

    public const string PatchDeletedFile2Hunks =
        "diff --git a/a b/a\n"
        + "index 7f129fd..af431f2 100644\n"
        + "--- a/a\n"
        + "+++ b/a\n"
        + "@@ -1 +1 @@\n"
        + "-a contents 2\n"
        + "+a contents\n"
        + "diff --git a/c/d b/c/d\n"
        + "deleted file mode 100644\n"
        + "index 297efb8..0000000\n"
        + "--- a/c/d\n"
        + "+++ /dev/null\n"
        + "@@ -1 +0,0 @@\n"
        + "-c/d contents\n";

    public const string PatchDeletedFile2HunksShuffled =
        "diff --git a/c/d b/c/d\n"
        + "deleted file mode 100644\n"
        + "index 297efb8..0000000\n"
        + "--- a/c/d\n"
        + "+++ /dev/null\n"
        + "@@ -1 +0,0 @@\n"
        + "-c/d contents\n"
        + "diff --git a/a b/a\n"
        + "index 7f129fd..af431f2 100644\n"
        + "--- a/a\n"
        + "+++ b/a\n"
        + "@@ -1 +1 @@\n"
        + "-a contents 2\n"
        + "+a contents\n";

    public const string PatchSimpleCommit =
        "commit 15e119375018fba121cf58e02a9f17fe22df0df8\n"
        + "Author: Edward Thomson <ethomson@edwardthomson.com>\n"
        + "Date:   Wed Jun 14 13:31:20 2017 +0200\n"
        + "\n"
        + "    CHANGELOG: document git_filter_init and GIT_FILTER_INIT\n"
        + "\n"
        + "diff --git a/CHANGELOG.md b/CHANGELOG.md\n"
        + "index 1b9e0c90a..24ecba426 100644\n"
        + "--- a/CHANGELOG.md\n"
        + "+++ b/CHANGELOG.md\n"
        + "@@ -96,6 +96,9 @@ v0.26\n"
        + " * `git_transport_smart_proxy_options()' enables you to get the proxy options for\n"
        + "   smart transports.\n"
        + "\n"
        + "+* The `GIT_FILTER_INIT` macro and the `git_filter_init` function are provided\n"
        + "+  to initialize a `git_filter` structure.\n"
        + "+\n"
        + " ### Breaking API changes\n"
        + "\n"
        + " * `clone_checkout_strategy` has been removed from\n";

    public const string PatchMultipleHunks =
        "diff --git a/x b/x\n"
        + "index 0719398..fa0350c 100644\n"
        + "--- a/x\n"
        + "+++ b/x\n"
        + "@@ -1,5 +1,4 @@\n"
        + " 1\n"
        + "-2\n"
        + " 3\n"
        + " 4\n"
        + " 5\n"
        + "@@ -7,3 +6,4 @@\n"
        + " 7\n"
        + " 8\n"
        + " 9\n"
        + "+10\n";

    public const string PatchMultipleFiles =
        "diff --git a/x b/x\n"
        + "index 8a1218a..7059ba5 100644\n"
        + "--- a/x\n"
        + "+++ b/x\n"
        + "@@ -1,5 +1,4 @@\n"
        + " 1\n"
        + " 2\n"
        + "-3\n"
        + " 4\n"
        + " 5\n"
        + "diff --git a/y b/y\n"
        + "index e006065..9405325 100644\n"
        + "--- a/y\n"
        + "+++ b/y\n"
        + "@@ -1,4 +1,5 @@\n"
        + " a\n"
        + " b\n"
        + "+c\n"
        + " d\n"
        + " e\n";

    public const string FilePrependAndAppend =
        "first and\n"
        + "this is some context!\n"
        + "around some lines\n"
        + "that will change\n"
        + "yes it is!\n"
        + "(this line is changed)\n"
        + "and this\n"
        + "is additional context\n"
        + "last lines\n";

    public const string PatchOriginalToPrependAndAppend =
        "diff --git a/file.txt b/file.txt\n"
        + "index 9432026..f282430 100644\n"
        + "--- a/file.txt\n"
        + "+++ b/file.txt\n"
        + "@@ -1,4 +1,4 @@\n"
        + "-hey!\n"
        + "+first and\n"
        + " this is some context!\n"
        + " around some lines\n"
        + " that will change\n"
        + "@@ -6,4 +6,4 @@ yes it is!\n"
        + " (this line is changed)\n"
        + " and this\n"
        + " is additional context\n"
        + "-below it!\n"
        + "+last lines\n";

    public const string PatchOriginalToEmptyFile =
        "diff --git a/file.txt b/file.txt\n"
        + "index 9432026..e69de29 100644\n"
        + "--- a/file.txt\n"
        + "+++ b/file.txt\n"
        + "@@ -1,9 +0,0 @@\n"
        + "-hey!\n"
        + "-this is some context!\n"
        + "-around some lines\n"
        + "-that will change\n"
        + "-yes it is!\n"
        + "-(this line is changed)\n"
        + "-and this\n"
        + "-is additional context\n"
        + "-below it!\n";

    public const string PatchEmptyFileToOriginal =
        "diff --git a/file.txt b/file.txt\n"
        + "index e69de29..9432026 100644\n"
        + "--- a/file.txt\n"
        + "+++ b/file.txt\n"
        + "@@ -0,0 +1,9 @@\n"
        + "+hey!\n"
        + "+this is some context!\n"
        + "+around some lines\n"
        + "+that will change\n"
        + "+yes it is!\n"
        + "+(this line is changed)\n"
        + "+and this\n"
        + "+is additional context\n"
        + "+below it!\n";

    public const string PatchAddOriginal =
        "diff --git a/file.txt b/file.txt\n"
        + "new file mode 100644\n"
        + "index 0000000..9432026\n"
        + "--- /dev/null\n"
        + "+++ b/file.txt\n"
        + "@@ -0,0 +1,9 @@\n"
        + "+hey!\n"
        + "+this is some context!\n"
        + "+around some lines\n"
        + "+that will change\n"
        + "+yes it is!\n"
        + "+(this line is changed)\n"
        + "+and this\n"
        + "+is additional context\n"
        + "+below it!\n";

    public const string PatchDeleteOriginal =
        "diff --git a/file.txt b/file.txt\n"
        + "deleted file mode 100644\n"
        + "index 9432026..0000000\n"
        + "--- a/file.txt\n"
        + "+++ /dev/null\n"
        + "@@ -1,9 +0,0 @@\n"
        + "-hey!\n"
        + "-this is some context!\n"
        + "-around some lines\n"
        + "-that will change\n"
        + "-yes it is!\n"
        + "-(this line is changed)\n"
        + "-and this\n"
        + "-is additional context\n"
        + "-below it!\n";

    public const string PatchRenameExact =
        "diff --git a/file.txt b/newfile.txt\n"
        + "similarity index 100%\n"
        + "rename from file.txt\n"
        + "rename to newfile.txt\n";

    public const string PatchRenameExactWithMode =
        "diff --git a/RENAMED.md b/README.md\n"
        + "old mode 100644\n"
        + "new mode 100755\n"
        + "similarity index 100%\n"
        + "rename from RENAMED.md\n"
        + "rename to README.md\n";

    public const string PatchRenameSimilar =
        "diff --git a/file.txt b/newfile.txt\n"
        + "similarity index 77%\n"
        + "rename from file.txt\n"
        + "rename to newfile.txt\n"
        + "index 9432026..cd8fd12 100644\n"
        + "--- a/file.txt\n"
        + "+++ b/newfile.txt\n"
        + "@@ -3,7 +3,7 @@ this is some context!\n"
        + " around some lines\n"
        + " that will change\n"
        + " yes it is!\n"
        + "-(this line is changed)\n"
        + "+(THIS line is changed!)\n"
        + " and this\n"
        + " is additional context\n"
        + " below it!\n";

    public const string PatchRenameExactQuotedname =
        "diff --git a/file.txt \"b/foo\\\"bar.txt\"\n"
        + "similarity index 100%\n"
        + "rename from file.txt\n"
        + "rename to \"foo\\\"bar.txt\"\n";

    public const string PatchRenameSimilarQuotedname =
        "diff --git a/file.txt \"b/foo\\\"bar.txt\"\n"
        + "similarity index 77%\n"
        + "rename from file.txt\n"
        + "rename to \"foo\\\"bar.txt\"\n"
        + "index 9432026..cd8fd12 100644\n"
        + "--- a/file.txt\n"
        + "+++ \"b/foo\\\"bar.txt\"\n"
        + "@@ -3,7 +3,7 @@ this is some context!\n"
        + " around some lines\n"
        + " that will change\n"
        + " yes it is!\n"
        + "-(this line is changed)\n"
        + "+(THIS line is changed!)\n"
        + " and this\n"
        + " is additional context\n"
        + " below it!\n";

    public const string PatchModechangeUnchanged =
        "diff --git a/file.txt b/file.txt\n"
        + "old mode 100644\n"
        + "new mode 100755\n";

    public const string PatchModechangeModified =
        "diff --git a/file.txt b/file.txt\n"
        + "old mode 100644\n"
        + "new mode 100755\n"
        + "index 9432026..cd8fd12\n"
        + "--- a/file.txt\n"
        + "+++ b/file.txt\n"
        + "@@ -3,7 +3,7 @@ this is some context!\n"
        + " around some lines\n"
        + " that will change\n"
        + " yes it is!\n"
        + "-(this line is changed)\n"
        + "+(THIS line is changed!)\n"
        + " and this\n"
        + " is additional context\n"
        + " below it!\n";

    public const string PatchNoisy =
        "This is some\n"
        + "leading noise\n"
        + "@@ - that\n"
        + "looks like a hunk header\n"
        + "but actually isn't and should parse ok\n"
        + "diff --git a/file.txt b/file.txt\n"
        + "index 9432026..cd8fd12 100644\n"
        + "--- a/file.txt\n"
        + "+++ b/file.txt\n"
        + "@@ -3,7 +3,7 @@ this is some context!\n"
        + " around some lines\n"
        + " that will change\n"
        + " yes it is!\n"
        + "-(this line is changed)\n"
        + "+(THIS line is changed!)\n"
        + " and this\n"
        + " is additional context\n"
        + " below it!\n"
        + "plus some trailing garbage for good measure\n";

    public const string PatchNoisyNocontext =
        "This is some\n"
        + "leading noise\n"
        + "@@ - that\n"
        + "looks like a hunk header\n"
        + "but actually isn't and should parse ok\n"
        + "diff --git a/file.txt b/file.txt\n"
        + "index 9432026..cd8fd12 100644\n"
        + "--- a/file.txt\n"
        + "+++ b/file.txt\n"
        + "@@ -6 +6 @@ yes it is!\n"
        + "-(this line is changed)\n"
        + "+(THIS line is changed!)\n"
        + "plus some trailing garbage for good measure\n";

    public const string PatchTruncated1 =
        "diff --git a/file.txt b/file.txt\n"
        + "index 9432026..cd8fd12 100644\n"
        + "--- a/file.txt\n"
        + "+++ b/file.txt\n"
        + "@@ -3,7 +3,7 @@ this is some context!\n"
        + " around some lines\n"
        + " that will change\n"
        + " yes it is!\n"
        + "-(this line is changed)\n"
        + "+(THIS line is changed!)\n"
        + " and this\n";

    public const string PatchTruncated2 =
        "diff --git a/file.txt b/file.txt\n"
        + "index 9432026..cd8fd12 100644\n"
        + "--- a/file.txt\n"
        + "+++ b/file.txt\n"
        + "@@ -3,7 +3,7 @@ this is some context!\n"
        + " around some lines\n"
        + "-(this line is changed)\n"
        + "+(THIS line is changed!)\n"
        + " and this\n"
        + " is additional context\n"
        + " below it!\n";

    public const string PatchTruncated3 =
        "diff --git a/file.txt b/file.txt\n"
        + "index 9432026..cd8fd12 100644\n"
        + "--- a/file.txt\n"
        + "+++ b/file.txt\n"
        + "@@ -3,7 +3,7 @@ this is some context!\n"
        + " around some lines\n"
        + " that will change\n"
        + " yes it is!\n"
        + "+(THIS line is changed!)\n"
        + " and this\n"
        + " is additional context\n"
        + " below it!\n";

    public const string FileEmptyContextOriginal =
        "this\n"
        + "has\n"
        + "an\n"
        + "\n"
        + "empty\n"
        + "context\n"
        + "line\n";

    public const string FileEmptyContextModified =
        "this\n"
        + "has\n"
        + "an\n"
        + "\n"
        + "empty...\n"
        + "context\n"
        + "line\n";

    public const string PatchEmptyContext =
        "diff --git a/file.txt b/file.txt\n"
        + "index 398d2df..bb15234 100644\n"
        + "--- a/file.txt\n"
        + "+++ b/file.txt\n"
        + "@@ -2,6 +2,6 @@ this\n"
        + " has\n"
        + " an\n"
        + "\n"
        + "-empty\n"
        + "+empty...\n"
        + " context\n"
        + " line\n";

    public const string FileAppendNoNl =
        "hey!\n"
        + "this is some context!\n"
        + "around some lines\n"
        + "that will change\n"
        + "yes it is!\n"
        + "(this line is changed)\n"
        + "and this\n"
        + "is additional context\n"
        + "below it!\n"
        + "added line with no nl";

    public const string PatchAppendNoNl =
        "diff --git a/file.txt b/file.txt\n"
        + "index 9432026..83759c0 100644\n"
        + "--- a/file.txt\n"
        + "+++ b/file.txt\n"
        + "@@ -7,3 +7,4 @@ yes it is!\n"
        + " and this\n"
        + " is additional context\n"
        + " below it!\n"
        + "+added line with no nl\n"
        + "\\ No newline at end of file\n";

    public const string PatchAppendNoNlInOldFile =
        "diff --git a/file.txt b/file.txt\n"
        + "index 9432026..83759c0 100644\n"
        + "--- a/file.txt\n"
        + "+++ b/file.txt\n"
        + "@@ -1,1 +1,1 @@\n"
        + "-foo\n"
        + "\\ No newline at end of file\n"
        + "+foo\n";

    public const string PatchNameWhitespace =
        "diff --git a/file with spaces.txt b/file with spaces.txt\n"
        + "index 9432026..83759c0 100644\n"
        + "--- a/file with spaces.txt\n"
        + "+++ b/file with spaces.txt\n"
        + "@@ -0,3 +0,2 @@\n"
        + " and this\n"
        + "-is additional context\n"
        + " below it!\n";

    public const string PatchCorruptGitHeader =
        "diff --git a/file.txt\n"
        + "index 9432026..0f39b9a 100644\n"
        + "--- a/file.txt\n"
        + "+++ b/file.txt\n"
        + "@@ -0,0 +1 @@\n"
        + "+insert at front\n";

    public const string PatchCorruptMissingNewFile =
        "diff --git a/file.txt b/file.txt\n"
        + "index 9432026..cd8fd12 100644\n"
        + "--- a/file.txt\n"
        + "@@ -6 +6 @@ yes it is!\n"
        + "-(this line is changed)\n"
        + "+(THIS line is changed!)\n";

    public const string PatchCorruptMissingOldFile =
        "diff --git a/file.txt b/file.txt\n"
        + "index 9432026..cd8fd12 100644\n"
        + "+++ b/file.txt\n"
        + "@@ -6 +6 @@ yes it is!\n"
        + "-(this line is changed)\n"
        + "+(THIS line is changed!)\n";

    public const string PatchCorruptNoChanges =
        "diff --git a/file.txt b/file.txt\n"
        + "index 9432026..cd8fd12 100644\n"
        + "--- a/file.txt\n"
        + "+++ b/file.txt\n"
        + "@@ -0,0 +0,0 @@ yes it is!\n";

    public const string PatchCorruptMissingHunkHeader =
        "diff --git a/file.txt b/file.txt\n"
        + "index 9432026..cd8fd12 100644\n"
        + "--- a/file.txt\n"
        + "+++ b/file.txt\n"
        + "-(this line is changed)\n"
        + "+(THIS line is changed!)\n";

    public const string PatchNotAPatch =
        "+++this is not\n"
        + "--actually even\n"
        + " a legitimate \n"
        + "+patch file\n"
        + "-it's something else\n"
        + " entirely!";

    public const string PatchBinaryLiteral =
        "diff --git a/binary.bin b/binary.bin\n"
        + "index bd474b2519cc15eab801ff851cc7d50f0dee49a1..9ac35ff15cd8864aeafd889e4826a3150f0b06c4 100644\n"
        + "GIT binary patch\n"
        + "literal 5\n"
        + "Mc${NkU}WL~000&M4gdfE\n"
        + "\n"
        + "literal 3\n"
        + "Kc${Nk-~s>u4FC%O\n"
        + "\n";

    public const string PatchBinaryDelta =
        "diff --git a/binary.bin b/binary.bin\n"
        + "index 27184d9883b12c4c9c54b4a31137603586169f51..7c94f9e60bf366033d98e0d551ae37d30faef74a 100644\n"
        + "GIT binary patch\n"
        + "delta 48\n"
        + "kc$~Y)c#%<%fq{_;hPk4EV4`4>uxE%K7m7r%|HL+L0In7XGynhq\n"
        + "\n"
        + "delta 48\n"
        + "mc$~Y)c#%<%fq{_;hPgsAGK(h)CJASj=y9P)1m{m|^9BI99|yz$\n"
        + "\n";

    public const string PatchBinaryAdd =
        "diff --git a/binary.bin b/binary.bin\n"
        + "new file mode 100644\n"
        + "index 0000000000000000000000000000000000000000..7c94f9e60bf366033d98e0d551ae37d30faef74a\n"
        + "GIT binary patch\n"
        + "literal 209\n"
        + "zc${60u?oUK5JXSQe8qG&;(u6KC<u0&+$Ohh?#kUJlD{_rLCL^0!@QXgcKh&k^H>C_\n"
        + "zAhe=XX7rNzh<3&##YcwqNHmEKsP<&&m~%Zf;eX@Khr$?aExDmfqyyt+#l^I)3+LMg\n"
        + "kxnAIj9Pfn_|Gh`fP7tlm6j#y{FJYg_IifRlR^R@A08f862mk;8\n"
        + "\n"
        + "literal 0\n"
        + "Hc$@<O00001\n"
        + "\n";

    public const string PatchBinaryDelete =
        "diff --git a/binary.bin b/binary.bin\n"
        + "deleted file mode 100644\n"
        + "index 7c94f9e60bf366033d98e0d551ae37d30faef74a..0000000000000000000000000000000000000000\n"
        + "GIT binary patch\n"
        + "literal 0\n"
        + "Hc$@<O00001\n"
        + "\n"
        + "literal 209\n"
        + "zc${60u?oUK5JXSQe8qG&;(u6KC<u0&+$Ohh?#kUJlD{_rLCL^0!@QXgcKh&k^H>C_\n"
        + "zAhe=XX7rNzh<3&##YcwqNHmEKsP<&&m~%Zf;eX@Khr$?aExDmfqyyt+#l^I)3+LMg\n"
        + "kxnAIj9Pfn_|Gh`fP7tlm6j#y{FJYg_IifRlR^R@A08f862mk;8\n"
        + "\n";

    public const string PatchBinaryNotReversible =
        "diff --git a/binary.bin b/binary.bin\n"
        + "index 27184d9883b12c4c9c54b4a31137603586169f51..7c94f9e60bf366033d98e0d551ae37d30faef74a 100644\n"
        + "GIT binary patch\n"
        + "literal 5\n"
        + "Mc${NkU}WL~000&M4gdfE\n"
        + "\n"
        + "delta 48\n"
        + "mc$~Y)c#%<%fq{_;hPgsAGK(h)CJASj=y9P)1m{m|^9BI99|yz$\n"
        + "\n";

    public const string PatchBinaryNotPrinted =
        "diff --git a/binary.bin b/binary.bin\n"
        + "index 27184d9..7c94f9e 100644\n"
        + "Binary files a/binary.bin and b/binary.bin differ\n";

    public const string PatchAddBinaryNotPrinted =
        "diff --git a/test.bin b/test.bin\n"
        + "new file mode 100644\n"
        + "index 0000000..9e0f96a\n"
        + "Binary files /dev/null and b/test.bin differ\n";

    public const string PatchOriginalNewFileWithSpace =
        "diff --git a/sp ace.txt b/sp ace.txt\n"
        + "new file mode 100644\n"
        + "index 000000000..789819226\n"
        + "--- /dev/null\n"
        + "+++ b/sp ace.txt\n"
        + "@@ -0,0 +1 @@\n"
        + "+a\n";

    public const string PatchDeleteFileWithSpace =
        "diff --git a/sp ace.txt b/sp ace.txt\n"
        + "deleted file mode 100644\n"
        + "index 789819226..000000000\n"
        + "--- a/sp ace.txt\n"
        + "+++ /dev/null\n"
        + "@@ -1 +0,0 @@\n"
        + "-a\n";

    public const string PatchAddEmptyFile =
        "diff --git a/file b/file\n"
        + "new file mode 100644\n"
        + "index 0000000000000000000000000000000000000000..e69de29bb2d1d6434b8b29ae775ad8c2e48c5391\n";

    public const string PatchAddEmptyFileMultiple =
        "diff --git a/file b/file\n"
        + "new file mode 100644\n"
        + "index 0000000000000000000000000000000000000000..e69de29bb2d1d6434b8b29ae775ad8c2e48c5391\n"
        + "diff --git a/other b/other\n"
        + "new file mode 100644\n"
        + "index 0000000000000000000000000000000000000000..e69de29bb2d1d6434b8b29ae775ad8c2e48c5391\n";

    public const string PatchCrlf =
        "diff --git a/test-file b/test-file\r\n"
        + "new file mode 100644\r\n"
        + "index 0000000..af431f2 100644\r\n"
        + "--- /dev/null\r\n"
        + "+++ b/test-file\r\n"
        + "@@ -0,0 +1 @@\r\n"
        + "+a contents\r\n";

    public const string PatchNoExtendedHeaders =
        "diff --git a/file b/file\n"
        + "--- a/file\n"
        + "+++ b/file\n"
        + "@@ -1,3 +1,3 @@\n"
        + " a\n"
        + "-b\n"
        + "+bb\n"
        + " c\n";

    public const string PatchBinaryFileWithMissingPaths =
        "diff --git  \n"
        + "--- \n"
        + "+++ \n"
        + "Binary files ";

    public const string PatchBinaryFileWithWhitespacePaths =
        "diff --git a/file b/file\n"
        + "---  \n"
        + "+++  \n"
        + "Binary files ";

    public const string PatchBinaryFileWithQuotedEmptyPaths =
        "diff --git a/file b/file\n"
        + "--- \"\"\n"
        + "+++ \"\"\n"
        + "Binary files ";

    public const string PatchBinaryFilePathWithSpaces =
        "diff --git a b c d e f\n"
        + "--- a b c\n"
        + "+++ d e f\n"
        + "Binary files a b c and d e f differ";

    public const string PatchBinaryFilePathWithoutBodyPaths =
        "diff --git a b c d e f\n"
        + "--- \n"
        + "+++ \n"
        + "Binary files a b c and d e f differ";

    public const string PatchBinaryFileWithTruncatedDelta =
        "diff --git a/file b/file\n"
        + "index 1420..b71f\n"
        + "GIT binary patch\n"
        + "delta 7\n"
        + "d";

    public const string PatchMultipleOldPaths =
        "diff --git  \n"
        + "---  \n"
        + "+++ \n"
        + "index 0000..7DDb\n"
        + "--- \n";

    public const string PatchIntmaxNewLines =
        "diff --git a/file b/file\n"
        + "--- a/file\n"
        + "+++ b/file\n"
        + "@@ -0 +2147483647 @@\n"
        + "\n"
        + "  ";

    public static readonly byte[] FileBinaryLiteralOriginal =
    [
        0x00, 0x00, 0x0a
    ];

    public static readonly byte[] FileBinaryLiteralModified =
    [
        0x00, 0x00, 0x01, 0x02, 0x0a
    ];

    public static readonly byte[] FileBinaryDeltaOriginal =
    [
        0x00, 0x00, 0x01, 0x02, 0x00, 0x00, 0x01, 0x02, 0x00, 0x00, 0x01, 0x02, 0x0a, 0x54, 0x68, 0x69,
        0x73, 0x20, 0x69, 0x73, 0x20, 0x61, 0x20, 0x62, 0x69, 0x6e, 0x61, 0x72, 0x79, 0x20, 0x66, 0x69,
        0x6c, 0x65, 0x2c, 0x20, 0x62, 0x79, 0x20, 0x76, 0x69, 0x72, 0x74, 0x75, 0x65, 0x20, 0x6f, 0x66,
        0x20, 0x68, 0x61, 0x76, 0x69, 0x6e, 0x67, 0x20, 0x73, 0x6f, 0x6d, 0x65, 0x20, 0x6e, 0x75, 0x6c,
        0x6c, 0x73, 0x2e, 0x0a, 0x00, 0x00, 0x01, 0x02, 0x00, 0x00, 0x01, 0x02, 0x00, 0x00, 0x01, 0x02,
        0x0a, 0x57, 0x65, 0x27, 0x72, 0x65, 0x20, 0x67, 0x6f, 0x69, 0x6e, 0x67, 0x20, 0x74, 0x6f, 0x20,
        0x63, 0x68, 0x61, 0x6e, 0x67, 0x65, 0x20, 0x70, 0x6f, 0x72, 0x74, 0x69, 0x6f, 0x6e, 0x73, 0x20,
        0x6f, 0x66, 0x20, 0x69, 0x74, 0x2e, 0x0a, 0x00, 0x00, 0x01, 0x02, 0x00, 0x00, 0x01, 0x02, 0x00,
        0x00, 0x01, 0x02, 0x0a, 0x53, 0x6f, 0x20, 0x74, 0x68, 0x61, 0x74, 0x20, 0x77, 0x65, 0x20, 0x67,
        0x69, 0x74, 0x20, 0x61, 0x20, 0x62, 0x69, 0x6e, 0x61, 0x72, 0x79, 0x20, 0x64, 0x65, 0x6c, 0x74,
        0x61, 0x20, 0x69, 0x6e, 0x73, 0x74, 0x65, 0x61, 0x64, 0x20, 0x6f, 0x66, 0x20, 0x74, 0x68, 0x65,
        0x20, 0x64, 0x65, 0x66, 0x6c, 0x61, 0x74, 0x65, 0x64, 0x20, 0x63, 0x6f, 0x6e, 0x74, 0x65, 0x6e,
        0x74, 0x73, 0x2e, 0x0a, 0x00, 0x00, 0x01, 0x02, 0x00, 0x00, 0x01, 0x02, 0x00, 0x00, 0x01, 0x02,
        0x0a
    ];

    public static readonly byte[] FileBinaryDeltaModified =
    [
        0x00, 0x00, 0x01, 0x02, 0x00, 0x00, 0x01, 0x02, 0x00, 0x00, 0x01, 0x02, 0x0a, 0x5a, 0x5a, 0x5a,
        0x5a, 0x20, 0x69, 0x73, 0x20, 0x61, 0x20, 0x62, 0x69, 0x6e, 0x61, 0x72, 0x79, 0x20, 0x66, 0x69,
        0x6c, 0x65, 0x2c, 0x20, 0x62, 0x79, 0x20, 0x76, 0x69, 0x72, 0x74, 0x75, 0x65, 0x20, 0x6f, 0x66,
        0x20, 0x68, 0x61, 0x76, 0x69, 0x6e, 0x67, 0x20, 0x73, 0x6f, 0x6d, 0x65, 0x20, 0x6e, 0x75, 0x6c,
        0x6c, 0x73, 0x2e, 0x0a, 0x00, 0x00, 0x01, 0x02, 0x00, 0x00, 0x01, 0x02, 0x00, 0x00, 0x01, 0x02,
        0x0a, 0x57, 0x65, 0x27, 0x72, 0x65, 0x20, 0x67, 0x6f, 0x69, 0x6e, 0x67, 0x20, 0x74, 0x6f, 0x20,
        0x63, 0x68, 0x61, 0x6e, 0x67, 0x65, 0x20, 0x70, 0x6f, 0x72, 0x74, 0x69, 0x6f, 0x6e, 0x73, 0x20,
        0x6f, 0x66, 0x20, 0x49, 0x54, 0x2e, 0x0a, 0x00, 0x00, 0x01, 0x02, 0x00, 0x00, 0x01, 0x02, 0x00,
        0x00, 0x01, 0x02, 0x0a, 0x53, 0x4f, 0x20, 0x74, 0x68, 0x61, 0x74, 0x20, 0x77, 0x65, 0x20, 0x67,
        0x69, 0x74, 0x20, 0x61, 0x20, 0x62, 0x69, 0x6e, 0x61, 0x72, 0x79, 0x20, 0x64, 0x65, 0x6c, 0x74,
        0x61, 0x20, 0x69, 0x6e, 0x73, 0x74, 0x65, 0x61, 0x64, 0x20, 0x6f, 0x66, 0x20, 0x74, 0x68, 0x65,
        0x20, 0x64, 0x65, 0x66, 0x6c, 0x61, 0x74, 0x65, 0x64, 0x20, 0x63, 0x6f, 0x6e, 0x74, 0x65, 0x6e,
        0x74, 0x73, 0x2e, 0x0a, 0x00, 0x00, 0x01, 0x02, 0x00, 0x00, 0x01, 0x02, 0x00, 0x00, 0x01, 0x02,
        0x0a
    ];
}
