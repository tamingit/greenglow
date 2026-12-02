import { expect, test, type Locator } from '@playwright/test';
import { connect, endSessions, sessionOptions, signIn } from './helpers.ts';

function systemColor(node: Locator): Promise<string> {
  return node.evaluate((element) =>
    getComputedStyle(element).getPropertyValue('--system-color').trim(),
  );
}

test.describe('tab colours', () => {
  test('a tab and the band under the bar take the colour of its session’s theme', async ({
    browser,
  }) => {
    const page = await (await browser.newContext()).newPage();
    await signIn(page, 'dev.user@example.com');
    await endSessions(page);
    await page.goto('/');
    await connect(page, 'Developers only');
    const bar = page.locator('.app-bar');
    const tab = page.locator('.tab-item').first();

    const options = await sessionOptions(page);
    const themes = options.getByRole('group', { name: 'Theme' });
    await themes.getByRole('radio', { name: 'Blue' }).check();
    await expect(tab).toHaveAttribute('data-colored');
    expect(await systemColor(tab)).toBe('#1f5fae');
    await expect(bar).toHaveAttribute('data-colored');
    expect(await systemColor(bar)).toBe('#1f5fae');

    // Classic has no colour of its own.
    await themes.getByRole('radio', { name: 'Classic' }).check();
    await expect(page.locator('.tab-item').first()).not.toHaveAttribute('data-colored');
    await expect(bar).not.toHaveAttribute('data-colored');
    await page.keyboard.press('Escape');

    await endSessions(page);
    await page.context().close();
  });
});
