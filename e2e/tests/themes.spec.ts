import { expect, test, type Page } from '@playwright/test';
import {
  ADMIN,
  FAKE_PASSWORD,
  FAKE_USER,
  connect,
  endSessions,
  expectScreen,
  sessionOptions,
  signIn,
  type,
  viewOptions,
} from './helpers.ts';

/** A macro that picks option 4 (the list) on the fake IBM i's main menu. */
const OPEN_LIST =
  '<HAScript name="Open the list" description="Placeholder" timeout="60000" pausetime="300">\n' +
  '    <screen name="Screen1" entryscreen="true" exitscreen="true" transient="false">\n' +
  '        <description><oia status="NOTINHIBITED" optional="false" invertmatch="false" /></description>\n' +
  '        <actions><input value="\'4[enter]\'" row="0" col="0" movecursor="true" xlatehostkeys="true" encrypted="false" /></actions>\n' +
  '        <nextscreens timeout="0"></nextscreens>\n' +
  '    </screen>\n' +
  '</HAScript>\n';

/** The terminal's background as drawn, and whether it is in the GreenGlow look's structure. */
function background(page: Page): Promise<string> {
  return page.locator('#terminal').evaluate((t) => getComputedStyle(t).backgroundColor);
}

async function chooseTheme(page: Page, name: string): Promise<void> {
  const options = await sessionOptions(page);
  await options.getByRole('group', { name: 'Theme' }).getByText(name, { exact: true }).click();
  await options.getByRole('button', { name: 'Done' }).click();
}

test.describe('themes', () => {
  test('each session has its own theme, and light or dark is the whole app’s, kept for the user', async ({
    browser,
  }) => {
    // Reduced motion turns off the terminal's background fade, so a colour read just after a
    // theme change is the theme's own and not a step of the fade from the last one.
    const page = await (await browser.newContext({ reducedMotion: 'reduce' })).newPage();
    await signIn(page, 'themes.one@example.com');
    await endSessions(page);
    await page.goto('/');
    await connect(page, 'Fake IBM i');
    const terminal = page.locator('#terminal');
    await expect(terminal).toHaveClass(/classic/);

    await chooseTheme(page, 'Orange');
    await expect(terminal).toHaveClass(/greenglow/);
    const orange = await background(page);
    expect(orange).not.toBe('rgb(0, 0, 0)');

    // A second session starts in its connection's theme, Classic; the first keeps Orange.
    await page.keyboard.press('Alt+N');
    await expectScreen(page, /Sign On/);
    await expect(terminal).toHaveClass(/classic/);
    await page.keyboard.press('Alt+1');
    await expect(terminal).toHaveClass(/greenglow/);
    await expect.poll(() => background(page)).toBe(orange);

    // Dark: every session, and the page around them.
    await (
      await viewOptions(page)
    )
      .getByRole('radiogroup', { name: 'Light or dark' })
      .getByText('Dark')
      .click();
    await page.keyboard.press('Escape');
    await expect(page.locator('html')).toHaveAttribute('data-appearance', 'dark');
    await expect(terminal).toHaveClass(/night/);
    expect(await background(page)).not.toBe(orange);

    // Kept for the user: another browser opens dark too.
    const other = await (await browser.newContext()).newPage();
    await signIn(other, 'themes.one@example.com');
    await expect(other.locator('html')).toHaveAttribute('data-appearance', 'dark');
    await (
      await viewOptions(page)
    )
      .getByRole('radiogroup', { name: 'Light or dark' })
      .getByText('Light')
      .click();
    await expect(page.locator('html')).toHaveAttribute('data-appearance', 'light');
    await endSessions(page);
  });

  test('an administrator adds a theme, hides one, and gives a connection one', async ({
    browser,
  }) => {
    const admin = await (await browser.newContext()).newPage();
    await signIn(admin, ADMIN);
    await admin.goto('/admin.html#themes');
    const add = admin.getByRole('region', { name: 'Add a theme' });
    await add.getByLabel('Name').fill('Harbour');
    await add.getByLabel('Base colour').fill('#1f6f8b');
    await add.getByRole('button', { name: 'Add theme' }).click();
    await expect(admin.locator('#admin-message')).toContainText('Theme added');
    const pink = admin.getByRole('region', { name: 'Pink' });
    await pink.getByRole('button', { name: 'Hide from users' }).click();
    await expect(pink.getByText('hidden', { exact: true })).toBeVisible();

    await admin.goto('/admin.html#connections');
    const card = admin.locator('.admin-card[data-connection="restricted"]');
    await card.getByLabel('Theme').selectOption({ label: 'Harbour' });
    await card.getByRole('button', { name: 'Save' }).click();
    await expect(admin.locator('#admin-message')).toContainText('Saved Developers only');

    try {
      const page = await (await browser.newContext()).newPage();
      await signIn(page, 'dev.user@example.com');
      await endSessions(page);
      await page.goto('/');
      await connect(page, 'Developers only');
      await expect(page.locator('#terminal')).toHaveClass(/greenglow/);
      const options = await sessionOptions(page);
      const themes = options.getByRole('group', { name: 'Theme' });
      await expect(themes.getByRole('radio', { name: 'Harbour' })).toBeChecked();
      await expect(themes.getByText('Pink', { exact: true })).toHaveCount(0);
      await page.keyboard.press('Escape');
      await endSessions(page);
    } finally {
      await admin.goto('/admin.html#connections');
      await card.getByLabel('Theme').selectOption({ label: 'The page’s default' });
      await card.getByRole('button', { name: 'Save' }).click();
      await expect(admin.locator('#admin-message')).toContainText('Saved Developers only');
      await admin.goto('/admin.html#themes');
      await admin
        .getByRole('region', { name: 'Pink' })
        .getByRole('button', { name: 'Show to users' })
        .click();
      admin.once('dialog', (dialog) => void dialog.accept());
      await admin
        .getByRole('region', { name: 'Harbour' })
        .getByRole('button', { name: 'Remove' })
        .click();
      await expect(admin.locator('#admin-message')).toContainText('Removed Harbour');
    }
  });

  test('a user saves a session by name and opens it again as it was, playing its macro once signed on', async ({
    page,
  }) => {
    await signIn(page, 'themes.saved@example.com');
    await endSessions(page);
    const made = await page.request.post('/api/macros', {
      data: { name: 'Open the list', content: OPEN_LIST },
      headers: { origin: new URL(page.url()).origin },
    });
    expect(made.ok()).toBe(true);
    await page.goto('/');
    await connect(page, 'Fake IBM i');
    let options = await sessionOptions(page);
    await options.getByRole('group', { name: 'Theme' }).getByText('Teal', { exact: true }).click();
    await options.getByRole('group', { name: 'Rule line' }).getByText('Crosshair').click();
    const save = options.getByRole('group', { name: 'Save this session' });
    await save.getByLabel('Name').fill('Night orders');
    await save.getByLabel('After sign-on, play').selectOption({ label: 'Open the list' });
    await save.getByRole('button', { name: 'Save', exact: true }).click();
    await expect(options.getByRole('status')).toContainText('Saved as Night orders');
    await options.getByRole('button', { name: 'Done' }).click();
    const teal = await background(page);

    // A new tab offers it; opening it brings its theme and rule line.
    await page.keyboard.press('Alt+N');
    const saved = page.getByRole('group', { name: 'Saved sessions' });
    await expect(saved.getByRole('button', { name: /^Night orders/ })).toBeVisible();
    await expect(page.locator('#terminal')).toHaveClass(/classic/);
    await saved.getByRole('button', { name: /^Night orders/ }).click();
    await expectScreen(page, /Sign On/);
    await expect(page.locator('#terminal')).toHaveClass(/greenglow/);
    await expect.poll(() => background(page)).toBe(teal);
    await expect(page.locator('#terminal .rule-row')).toBeVisible();

    // Signed on, its macro plays: option 4 opens the list.
    await type(page, FAKE_USER);
    await page.keyboard.press('Tab');
    await page.keyboard.type(FAKE_PASSWORD);
    await page.keyboard.press('Enter');
    await expectScreen(page, /Work with Placeholder Items/);
    await expect(page.locator('#status-text')).toContainText('Played Open the list');

    // Removed from Session options, it is offered no more.
    options = await sessionOptions(page);
    await options.getByRole('button', { name: 'Remove saved session' }).click();
    await expect(options.getByRole('status')).toContainText('no longer saved');
    await options.getByRole('button', { name: 'Done' }).click();
    // With one system and nothing saved, a new tab connects at once again.
    await page.keyboard.press('Alt+N');
    await expectScreen(page, /Sign On/);
    await expect(page.getByRole('group', { name: 'Saved sessions' })).toBeHidden();
    await endSessions(page);
  });
});
