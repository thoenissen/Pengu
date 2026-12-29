Role: planner
Commit: dda33da1857612c654a3c343dcbbad993c7628c9
Verdict: plan ready

## Goal

An administrator gets a navigation bar with Overview, Twitch and Settings, next to the existing user name and sign-out button. On the new settings page they enter the Twitch client ID and client secret. Both are stored in the database, apply immediately and survive a restart; the secret is encrypted and never shown again. All pages fit a phone that is 360 pixels wide.

## Acceptance criteria

| Criterion | Met by | Test |
|---|---|---|
| Saved settings are used without a restart and are still there after one. | `TwitchSettingsService` reads the database on every call and caches nothing | `TwitchSettingsServiceTests.SavedCredentialsApplyImmediatelyAndSurviveRestart`, `SettingsPageTests.SavedSettingsAreUsed` |
| Secrets are encrypted in the database. | `TwitchSettingsService` protects the secret with Data Protection before it reaches the entity | `TwitchSettingsServiceTests.SecretIsEncrypted` |
| The page only shows whether a secret is set, and leaving the field empty keeps it. | The page gets a status without the secret; its password field never has a value; an empty secret leaves the row untouched | `SettingsPageTests.SecretIsNotRevealed`, `SettingsPageTests.EmptySecretKeepsStoredOne` |
| All pages are usable at a width of 360 pixels without horizontal scrolling. | Wrapping navigation, full-width form fields, breaking of long words in `app.css` | `PageWidthTests.PagesFitNarrowScreen` |

## Approach

### Storage (`src/Pengu/Infrastructure/Database`)

- New entity `Setting` with `Key` (primary key) and `Value` (required), both `string`. `PenguDbContext` gets `DbSet<Setting> Settings`; the key is configured with the `[Key]` attribute or in `OnModelCreating`.
- Migration `AddSettings`.

### Twitch settings (`src/Pengu/Features/Twitch`, new)

- `TwitchSettingsService`, scoped, uses `PenguDbContext` and `IDataProtectionProvider`:
  - `Task<TwitchSettingsStatus> GetStatusAsync(CancellationToken)`: client ID and `IsClientSecretSet`, without decrypting anything.
  - `Task<TwitchCredentials?> GetCredentialsAsync(CancellationToken)`: decrypted pair, or `null` when one of the two is missing. The Twitch connection (#8) will use it; until then only tests do.
  - `Task SaveAsync(string clientId, string? clientSecret, CancellationToken)`: trims both, writes both rows with one `SaveChangesAsync`, and does not touch the secret when it is null, empty or white space.
- Keys: `Twitch.ClientId` and `Twitch.ClientSecret`, as constants of the service. The protector's purpose is `Pengu.Settings` with the key as sub-purpose, so a ciphertext cannot be moved to another setting.
- `TwitchSettingsStatus` and `TwitchCredentials` are classes, not records: the generated `ToString` of a record would print the secret when it is logged.
- `TwitchServiceCollectionExtensions.AddPenguTwitch()` registers the service; `Program.cs` calls it.
- Decision: one service for the two settings instead of a generic settings store. Nothing else needs one yet, and the entity is already generic.
- Decision: no cache and no change event. Reading two rows is cheap and makes "without a restart" true by construction. #8 needs a trigger to reconnect and can add it where it is used.

### Settings page (`src/Pengu/Components/Pages/Settings.razor` and `.razor.cs`)

- Route `/settings`, no `[AllowAnonymous]`, so the fallback policy protects both `GET` and `POST`.
- Rendered statically, as AGENTS.md asks: `EditForm` with `FormName`, model through `[SupplyParameterFromForm]`, `DataAnnotationsValidator`. `EditForm` adds the antiforgery token.
- Model `SettingsInput` (own file, same folder): `ClientId` with `[Required]`, and `ClientSecret`.
- **The secret field is a plain `<input type="password" name="Input.ClientSecret">`, not `InputText`.** `InputText` writes the posted value back into the HTML, also after a failed validation; the plain field has no value to write. Both were checked with a throwaway page in a scratch clone; the form binding fills the property from the plain field.
- The secret field has `autocomplete="new-password"`, so a browser does not fill in a stored password and overwrite the secret unnoticed; the client ID has `autocomplete="off"`.
- After saving, the page renders again with the new status (no redirect).
- Heading "Settings", section "Twitch", labels "Client ID" and "Client secret". Next to the secret: "A client secret is set. Leave the field empty to keep it." or "No client secret is set." Button "Save". After saving: "The settings were saved." with `role="status"`.
- Validation: "Enter the client ID." when it is empty; "Enter the client secret." when none is stored and the field is empty, because one value alone is useless. No format check, because Twitch does not document one.

### Layout and overview (`src/Pengu/Components`)

- `MainLayout.razor`: links Overview (`/`, `NavLinkMatch.All`), Twitch (`/twitch`) and Settings (`/settings`) as `NavLink`, between the brand and `AccountNavigation`.
- The links are inside `AuthorizeView`, which uses the default policy, i.e. the administrator check. Concept 5 says an anonymous visitor only sees the start screen; a user on the access denied page could not use the links either. This hides controls only; the endpoints stay protected on their own. The check reuses the cached result of `AdministratorService`.
- `_Imports.razor` gets `Microsoft.AspNetCore.Components.Authorization`.
- `Home.razor`: title and heading become "Overview"; the state of the bot stays as it is. The class keeps its name.
- `AccountNavigation` already shows the user and the sign-out button; no change.
- Twitch page, as the maintainer decided: `src/Pengu/Features/Twitch/Notifications.razor`, route `/twitch`, title and heading "Twitch", text "Notifications cannot be managed yet." It lies outside `Components`, so it needs its own `@using` lines. #9 replaces the content.
- `app.css`: style for the links with a visible state for the active one; labels above fields; fields with `width: 100%`, `box-sizing: border-box`, a maximum width and `font: inherit` (smaller text makes iOS zoom in); `overflow-wrap: anywhere` on `main`. No menu that needs a script: three links wrap onto a second line.

## Discord surface

_None._

## Data and configuration

- Table `Settings` (`Key` text, primary key; `Value` text, not null), migration `AddSettings`, created and formatted as described in AGENTS.md.
- Settings `Twitch.ClientId` (plain text) and `Twitch.ClientSecret` (encrypted), without default values. No new environment variables.

## Concept and documentation

- `docs/concept.md`: no change; the plan matches 4.2, 5, 7 and 8.
- `docs/architecture.md`: `Features/Twitch` settings service, how secrets are encrypted, that settings are read on every use; *Web interface*: navigation, static form, why the secret field is not `InputText`.
- `docs/operations.md`: *Configuration* points to the settings page for the Twitch credentials; *Backup* says that the backup also holds the encrypted settings together with the keys that decrypt them; *Health and logs* says "overview page" instead of "start page".
- `README.md`: the note on the current state mentions the settings page.

## Tests

All in `tests/Pengu.Tests`.

Unit tests:

- `Components/MainLayoutTests` (new, bUnit; needs `AntiforgeryStateProviderStub` like `AccountNavigationTests`):
  - `AdministratorSeesNavigation`: the three links with their addresses.
  - `OthersSeeNoNavigation`: no links for an anonymous visitor and for a signed-in user without the permission.
- `Components/HomeTests.ShowsBotStatus`: also asserts the heading "Overview".
- `EndpointAccessTests` and `SecretsTests` cover the new pages without a change, because they enumerate the endpoints. In `SecretsTests` the settings page answers with an error, because that application has no database.
- `MigrationTests.ModelMatchesMigrations` covers the migration.

Integration tests (`Category=Integration`, `PostgresCollection`):

- `Features/Twitch/TwitchSettingsServiceTests` (new):
  - `SavedCredentialsApplyImmediatelyAndSurviveRestart`: a new scope of the same application and a second `PenguApplicationFactory` on the same connection string both return the saved pair. Also saves a second time and expects the new values.
  - `SecretIsEncrypted`: the stored value of the secret does not contain the plain text; the credentials return it.
  - `EmptySecretKeepsStoredOne` (null, empty, white space): the client ID changes, the secret stays.
  - `IncompleteCredentialsAreNotReturned`: `null` on an empty database.
- `Components/SettingsPageTests` (new), through HTTP as a signed-in administrator, with the hidden fields read from the form:
  - `SavedSettingsAreUsed`: after the `POST`, the service of the running application returns the values and the page shows the client ID.
  - `EmptySecretKeepsStoredOne`: a `POST` without a secret keeps it.
  - `SecretIsNotRevealed`: neither the answers to a valid and a rejected `POST`, nor a later `GET`, nor `LogCollector` contain the secret; the page says that one is set.
  - `IncompleteInputIsRejected`: a missing client ID, and a missing secret while none is stored, show their message and store nothing.
- `Components/PageWidthTests.PagesFitNarrowScreen` (new), with a browser in a container as the maintainer decided:
  - Pages: every page as administrator (enumerated through `ComponentTypeMetadata` as in `SecretsTests`), the start screen as anonymous visitor, and the settings page with its validation messages. Assert that the pages answered with their own content, so that an error page does not pass for the settings page.
  - The name of the user, `user-<ID>` in the stub, is replaced in the HTML by 32 wide characters, the longest name Discord allows.
  - One HTML file holds an iframe per page (`srcdoc`, 360 pixels wide, high enough to need no vertical scrollbar), with the content of `app.css` inlined and the scripts of the page removed. A script writes the `scrollWidth` of every document into `document.title`.
  - The container is created in the test after the pages were read. It gets the file through `WithResourceMapping` and keeps the default entry point of the image, which offers the DevTools interface on port 9222. The test waits until `GET /json/version` succeeds, opens the file with `PUT /json/new?file:///<file>` and polls `GET /json/list` with a time limit until the title holds the result. This needs only `HttpClient`.
  - It asserts that there is a result for every page and that none is above 360, and names the page that is too wide. A deliberately 500 pixel wide document in the same file has to exceed 360, which proves that the measuring works.
  - Image: `chromedp/headless-shell:160.0.8195.45@sha256:4e0b5aa7371da0f37d5aec4287254ee074753ad220a25206332a11459ae2e0b0`, as a constant of the test class. The digest is the one of the multi-platform index.

## Out of scope

- The check of the Twitch credentials, the state of the Twitch connection and the connection itself (#8).
- Managing notifications and the list of live channels (#9).
- Automatic refresh of the overview page: neither the issue nor the concept asks for it.

## Open questions

_None._

## Notes

- The overview page with the state of the bot, the signed-in user and the sign-out exist already from #6 and the skeleton; only the heading and the navigation are missing.
- The settings row of concept 7 includes a check of the Twitch credentials. #8 lists it in its scope, so it is not missing here.
- Changing the client ID and leaving the secret empty keeps the old secret, as the criterion says, although the pair will usually not work. The check in #8 will show that.
- Two simultaneous first saves can collide on the primary key; one of them then ends on the error page and the settings of the other are stored. Accepted, because only administrators save and a repetition succeeds.
- A stored secret cannot be decrypted when its Data Protection key is missing. Both are in the same database and the same backup, so the plan adds no handling for it.
- Docker is not available in the sandbox, so the integration tests only run in CI. The sandbox has PostgreSQL binaries under `/usr/lib/postgresql` and `google-chrome`, so the implementer can check the same behavior locally without committing anything for it.
- `chromedp/headless-shell` does not support `--dump-dom`: with the files of the pinned image unpacked in the sandbox, the command never returned. The way through port 9222 was tried with the same files and the default entry point, and returned 360 for the current header with three links and a name of 32 characters, and 516 for a page with a 500 pixel wide element. It was not tried through Testcontainers, because Docker is missing.
- The image contains only the DejaVu fonts, which are wider than the usual system fonts, so the measurement is on the strict side.
- Chrome only accepts requests to the DevTools interface whose host is an IP address or `localhost`. That holds for a local Docker and for the CI runner.
- Dependabot does not update the image, because its tag is in C# code, like the one of `postgres:18`.

## Revision

Replaces `01-planner.md` after the maintainer's answers in `00-lead.md`:

- Twitch entry of the navigation: option A. *Layout and overview* contains the page with the text "Notifications cannot be managed yet."
- Browser image in the tests: option A. *Tests* describes `PageWidthTests` with the pinned image and the existing Testcontainers package.

Changed beyond the answers: `01-planner.md` planned `--dump-dom` inside the container, which the image does not support (see *Notes*); the test now uses its DevTools interface over HTTP. Everything else is unchanged.

## Follow-up candidates

- The settings page offers no way to remove stored Twitch credentials; they can only be replaced. The issue does not ask for it. Without it, an administrator who stops using Twitch has to revoke the secret at Twitch or delete the rows `Twitch.ClientId` and `Twitch.ClientSecret` of the table `Settings`.
