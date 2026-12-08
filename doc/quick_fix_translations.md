Fixing Translation Conflicts
============================

To quickly fix translation merge conflicts do the following procedure:
- `git fetch origin`
- Make a copy of the changed translations `locale/en.po` -> `en.po.bak`. English is the main language so it can be usually assumed that no other language has text set yet for a new feature at this point.
- Reset all the localization files: `git checkout master -- locale`
- Create a commit with the message "Reset translations to prepare merge" and skip checks (`-n` flag) as commit would otherwise fail.
- Then merge "master" (or `origin/master` if local master branch is not up to date) into the current branch which should work cleanly. Abort the procedure if the merge is not successful.
- Run the localization script: `dotnet run --project Scripts -- localization`
- Then check the updated `locale/en.po` and copy all missing (`fuzzy`) translations from `en.po.bak` into the main `en.po` file.
- Finally commit the changes to the locale folder with the message "Redid translations after merge"
- As a last sanity check, the check script can be ran to make sure the translation files are logically fine: `dotnet run --project Scripts -- check localization`

If you are already in the middle of a merge that has conflicts in the
translation files, you can instead resolve it like this:
- Accept the other side (the branch being merged in, so "theirs" when merging `master`) for all `.po` and `.pot` files, except `locale/en.po`: `git checkout --theirs -- locale` and then `git checkout -m -- locale/en.po` to get the conflict markers back in `en.po`.
- Manually resolve the conflicts in `locale/en.po`. Accepting the source location (`#:`) lines from the other side is fine, but take care to not lose any translation strings from either side.
- Run the localization script: `dotnet run --project Scripts -- localization`
- Stage all of the changed locale files (`git add locale`) and then finish the merge with `git commit`. The localization script needs to be ran before committing, as the files taken from the other side aren't up to date and would fail the pre-commit checks.
