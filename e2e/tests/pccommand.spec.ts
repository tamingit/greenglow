// STRPCCMD: the fake IBM i's main menu option 5 asks to open a web page, option 6 to run a PC
// program. The web page opens in a new tab at once; the program's command shows in a dialog
// (as does the page when the browser won't open it). The IBM i gets Enter either way and goes
// back to its menu.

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

  test('opens a web page the command asks a browser for, in a new tab, with no dialog', async ({
    page,
    context,
  }) => {
    const opened = context.waitForEvent('page');
    await type(page, '5');
    await page.keyboard.press('Enter');
    await expect.poll(async () => (await opened).url()).toBe(PAGE);
    await expect(page.getByRole('alertdialog', { name: 'PC command' })).toHaveCount(0);
    await expectScreen(page, /PC command started/);
  });

  test('shows the page in a dialog to open when the browser won’t open it by itself', async ({
    page,
    context,
  }) => {
    // As a browser does without a recent key or click: window.open gives nothing.
    await page.evaluate(() => {
      window.open = () => null;
    });
    await type(page, '5');
    await page.keyboard.press('Enter');
    const dialog = page.getByRole('alertdialog', { name: 'PC command' });
    await expect(dialog.getByRole('textbox', { name: 'Command' })).toHaveValue(
      `rundll32 url.dll,FileProtocolHandler ${PAGE}`,
    );
    await expect(dialog).toContainText('A URL has been detected');
    await expect(dialog).toContainText(PAGE);
    await expectScreen(page, /PC command started/);
    expect(context.pages()).toHaveLength(1);
    await dialog.getByRole('button', { name: 'Close' }).click();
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
