# Contributing to Thrive

This is a guide for contributing to Thrive.

__Note: if you have an idea, share it on our [community
forums](https://community.revolutionarygamesstudio.com/) or check out
and vote on our [suggestions
site](https://suggestions.revolutionarygamesstudio.com/)!__ and don't
create an issue about it.

## GitHub Issues

Issues on our GitHub are not meant for general feedback. We only
accept bug reports about something not working. Team members after
consulting other team members are allowed to create issues about new
or improved features. If someone else creates such an issue, that
wasn't planned, it will be closed.

The bug report issue template should be used for bug reports. And please ensure the 
"triage" tag is set so that a team member then remembers to look at the issue and assign 
proper labels.

Issues that have not been confirmed by multiple people or a knowledgeable team member must 
be tagged as "more-reports-wanted" so that we can track which bugs are common and which are 
only seen once ever (and are such much lower priority to fix).

Issues should not be written by LLM or AI tools as they cannot verify on their own that the 
problems they find are actually problems in Thrive. Any bug report requires manual testing.

## Pull requests

First select an issue to work on. We have some issues tagged as good
first issue. You can also check the issues tagged as easy to find
something to start with. If you don't know how some issue should be
implemented feel free to ask on the issue.

Then follow the standard fork workflow:
https://gist.github.com/Chaser324/ce0505fbed06b947d962 to make the
required changes to fix the issue. You should check the documentation
in the "doc" folder as well as check Godot's
[documentation](https://docs.godotengine.org/en/stable/). Note that
you should check the [setup instructions](doc/setup_instructions.md)
for which version of Godot you need, as well as the version of the
Godot documentation you should read. As an introduction to Thrive
code, you can read [architecture.md](doc/architecture.md).

Please follow our [styleguide](doc/style_guide.md) when making your
changes to Thrive. Note that our styleguide has a section on Git
usage, which you should read!

Once your changes are complete, then open a pull request (PR) to this
repo and someone from the team will review your pull request. When
making changes in existing code you **must** read the comments on the
methods you modify, paying special attention to any comments really
close to your code change. This is because otherwise you will cause
bugs by not taking edge cases that existing methods have been coded
with in mind. Also, you need to update any comments that are no longer
accurate after your changes. Otherwise, the code base will become a
mess so we can't let this kind of sloppy code changes through reviews.

Note that currently it is not possible commit changes to Git LFS if
you are not a team member, so you need to ask someone from the team
for help if your PR includes changes to assets.

When opening a pull request, please use the closes or fixes keywords
to mark the issues the PR closes (as shown in the PR template). For example `closes #2000`. 
When the PR is then merged the linked issues are automatically closed.

When writing the description of your PR, make sure to keep the template intact so that the
workflow checklist is intact. The PR description *must start* with the rationale why the PR is
being made or what it fixes and this must be **human-written** text. You *may* use LLM or
other such tools to augment the PR description but the start must be your own words. But in
any case you have to check the entire description for accuracy. If there are any leftover
instructions on how to run Thrive tests, please remove them as AI tools love to add those
useless bits of text.

If there is a problem in a PR, please include new commits to the same
branch (PR). You can even force push to remove every single commit in
the PR and replace them with different ones. So there is no reason to
close a PR if changes are needed. Other than if you no longer plan to
finish it.

Before marking your PR as ready for review (not a draft) please work
through the PR testing checklist to not waste the reviewer's time if
they have to find basic issues in your PR:
https://wiki.revolutionarygamesstudio.com/wiki/Testing_Checklist

Note: the most important part is to test the change manually yourself in the game. This is the 
only way to verify if a fix or change actually works.

Requirements in GitHub issues are often vague, so please feel free to
ask for more details in the issue. If you contribute a feature or fix
that doesn't have an open issue, or a [dev
forum](https://forum.revolutionarygamesstudio.com/) discussion, we may
make a lot of gameplay related change requests before accepting. See
the next paragraph for what you need to do if we won't otherwise
accept your contribution. However, if the change you are making has many votes
on [our suggestions
site](https://suggestions.revolutionarygamesstudio.com/) that'll make
it much more likely to be accepted.

If you want to contribute a non-planned feature, then you must add
code to disable your changes. Note: currently we don't have an options
menu that could be used to enable inbuilt mods, so this is a bit
difficult at the time of writing.

If your PR breaks save compatibility (older saves no longer being
loadable) you should include new save object versions in your PR to keep compatibility. For 
bigger compatibility issues a save upgrader may need to be considered.

If your PR requires new translations or touches a part that uses translations,
please read the translations documentation linked in the next section.

Merging `master` into your PR branch often causes merge conflicts in the
translation (`.po` and `.pot`) files. Don't try to fix those by hand line by line;
instead follow the [procedure for fixing translation
conflicts](doc/quick_fix_translations.md), which is the quickest way to get them
resolved.

## Translating the game

You can find the necessary information about how to translate the game [here](doc/working_with_translations.md).

## LLM and other AI usage

If you use or are planning on using LLM or other generative AI in Thrive development, please 
read this section carefully.

Note: **this section only has guidance in relation to code contributions** and does not 
provide rules or guidance for other types of content, for example art, graphics, and sound.
For rules related to other areas, see our main website.

LLMs or agents *may* be used to help in Thrive code development. However, we have some 
limitations on the usage that must be followed. However, as anyone can contribute to Thrive, 
we cannot effectively enforce what tools are used on people's own computers 
when they work on Thrive. Because of this these rules focus on what is allowed in pull 
requests and the end results.

The first part of a pull request description must be human-written rationale on why the PR is 
needed or what is being done in the PR. LLMs may be used to *augment* the rest of the PR 
description but the start must be human-written. Also, the PR template text must be kept so 
that the workflow checkboxes are intact. The first workflow checkbox must be checked by the
human submitting the PR. This step includes a manual test by a human to verify all changes 
being done in the PR as AI tools cannot play Thrive. You must additionally read all of the PR 
description to ensure it is correct. If the AI-tool added a description on how to run Thrive 
tests, such description is most of the time totally useless and incorrect and must be removed. 
If such a thing is left in we will consider it a sign of low quality.

When receiving review comments from humans (Thrive code reviewers or outsiders), 
those comments must be replied to with human-written text.
We do not want to interact with AI replies to our review comments. 
If we suspect this, you have one chance to correct your behaviour, if not made up to the 
reviewers then we will close the offending pull request (and any future ones). 
AI *assistance* is allowed, but your communication to others must be your own words.

Including reasoning or other parts of agent output as part of your communication is allowed, 
*but* it cannot be the only part, and you must put in the effort to actually understand the 
reasoning and changes being done in your PR. This rule specifically exists to allow you to 
show other people how you used an agent so that they can also judge whether the agent was 
likely performing the task correctly.

Note: that as we cannot actually prevent anyone from using AI tools, we can only go off on the 
vibes of the PR description text and communication text. As such we need to balance between 
accusing someone of using AI tools too easily and not catching people spamming us with low 
quality AI-generated text.

If a pull request changes in-game text, that text must be human-written and may not be 
AI-generated text as it is final "content" that appears in the game. So any PR made with an AI 
agent needs to be careful that any of the text changed is not in the translations text and if
there is any need to add new translations, a human must write them.

A simple rule to remember: no AI-generated final content (like text) may appear in the game 
and no human-to-human messaging may be AI-generated.

For opening issues by an agent, see the separate section in this document called "GitHub 
Issues".

## Planning Board

The planning board contains all issues and pull requests grouped
by their priority and status. It can be found [here](https://github.com/orgs/Revolutionary-Games/projects/2).

We have a separate planning board for only graphics tasks for artist
to find things to work on:
https://github.com/orgs/Revolutionary-Games/projects/4

## Continuous integration checks

We use continuous integration (CI) systems to run automatic checks on
code before accepting it. After making a pull request please make sure
the CI jobs finish correctly on your code and fix any style
etc. errors they detect. Note that sometimes the CI jobs can
sporadically fail without you being at fault. If you are unsure if
that's the case (even after using the code checks locally), you can
ask someone from the team to look at the situation.

To view CI build logs and other information, press the "details" button on GitHub in the 
checks section.

<img src="https://randomthrivefiles.b-cdn.net/setup_instructions/images/viewing_ci_results.png" alt="rider godot plugin">

When the CI checks fail please try to correct as many issues at once
before pushing new commits as each new push triggers check jobs, which
will take a while if there are many of them (as we don't have infinite
number of CI runners). If there is a need to iterate a lot on fixing
the problems it is also preferable to run the checks locally before
pushing changes to make sure the checks are going to
pass. Instructions for running the checks locally are in the setup
instructions document
[here](doc/setup_instructions.md#running-the-format-checks).

When updating Godot import settings (meaning changing the settings for
an existing asset, if you just added a new one, you don't need to do
this), or adding new C# dependencies, you should update the cache
versions for CI. To do this you need to increment the relevant numbers
by 1 in `CIConfiguration.yml`. When updating the caches you must also
remember to update the `writeTo` cache. Otherwise, caching will not
work correctly. If you are unsure which cache names to increment,
please ask.

Godot does not reimport an asset just because its `.import` file
changed, so without a cache update the CI keeps using the old imported
version. The imported assets are stored in the `.godot/imported`
folder, which uses a shared cache on CI. So for import setting
changes, increment the version of that shared cache. The line
appears in multiple jobs (`build` and `format_test`) and all of them
must be updated to the same new version, for example change:

```yaml
        .godot/imported: v20-import
```

to:

```yaml
        .godot/imported: v21-import
```

## Getting help

If you have a question about an issue on how it should be solved,
please post your question on the issue itself.

If you need more general help check this category on our forums:
https://community.revolutionarygamesstudio.com/c/dev-help

## Joining the team

If you want to join the Revolutionary Games team, see this page:
https://revolutionarygamesstudio.com/get-involved/

You can join the team by making a non-trivial pull request that gets
accepted. Team members will be given write access to this repo once
they have done one accepted pull request.
