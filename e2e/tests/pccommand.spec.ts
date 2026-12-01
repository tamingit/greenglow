// STRPCCMD: the fake IBM i's main menu option 5 asks to open a web page, option 6 to run a PC
// program. The page shows each command in a dialog, with a button to open the web page; the
// IBM i gets Enter either way and goes back to its menu.

import { expect, test } from '@playwright/test';
import { connect, endSessions, expectScreen, signIn, signOnFake, type } from './helpers.ts';

const PAGE = 'https://example.com/greenglow-placeholder?page=1';

test.describe('STRPCCMD', () => {
  test.beforeEach(async ({ page, context }) => {
    // The placeholder page is answered here; nothing leaves the test.
    await context.route('https://example.com/**', (route) =>
      route.fulfill({ contentType: 'text/html', body: '<title>Placeholder</title>' }),
    );
    await signIn(page, 'pccommand@example.com');
    await endSessions(page);
    await page.reload();
    await connect(page, 'Fake IBM i');
    await signOnFake(page);
  });

  // Each test's session ends with it, so the suite stays clear of the server's session limit.
  test.afterEach(async ({ page }) => {
    await endSessions(page);
  });

  test('shows the command and opens its URL in a new window only when asked', async ({
    page,
    context,
  }) => {
    await type(page, '5');
    await page.keyboard.press('Enter');
    const dialog = page.getByRole('alertdialog', { name: 'PC command' });
    await expect(dialog.getByRole('textbox', { name: 'Command' })).toHaveValue(
      `rundll32 url.dll,FileProtocolHandler ${PAGE}`,
    );
    await expect(dialog).toContainText('A URL has been detected');
    await expect(dialog).toContainText(PAGE);
    // The IBM i got its Enter already; nothing opened by itself.
    await expectScreen(page, /PC command started/);
    expect(context.pages()).toHaveLength(1);

    const opened = context.waitForEvent('page');
    await dialog.getByRole('button', { name: /open the URL in a new window/ }).click();
    await expect.poll(async () => (await opened).url()).toBe(PAGE);
    await expect(dialog).toBeHidden();
  });

  test('copies a command that is not a web page, and offers no URL', async ({ page, context }) => {
    await context.grantPermissions(['clipboard-read', 'clipboard-write']);
    await type(page, '6');
    await page.keyboard.press('Enter');
    const dialog = page.getByRole('alertdialog', { name: 'PC command' });
    await expect(dialog.getByRole('textbox', { name: 'Command' })).toHaveValue(
      'notepad C:\\placeholder\\notes.txt',
    );
    await expect(dialog).not.toContainText('A URL has been detected');
    await dialog.getByRole('button', { name: 'Copy' }).click();
    await expect(dialog).toContainText('Copied.');
    expect(await page.evaluate(() => navigator.clipboard.readText())).toBe(
      'notepad C:\\placeholder\\notes.txt',
    );
    await dialog.getByRole('button', { name: 'Close' }).click();
    await expect(dialog).toBeHidden();
    await expectScreen(page, /PC command started/);
  });
});
