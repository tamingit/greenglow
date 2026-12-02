import { describe, expect, it } from 'vitest';
import { runsBrowser, webAddress } from '../src/pccommand.ts';

describe('the web page a PC command opens', () => {
  it('finds the address in the usual ways of opening one', () => {
    const url = 'https://example.com/page?a=1';
    expect(webAddress(`start ${url}`)).toBe(url);
    expect(webAddress(`cmd /c start "" "${url}"`)).toBe(url);
    expect(webAddress(`rundll32 url.dll,FileProtocolHandler ${url}`)).toBe(url);
    expect(webAddress(`explorer "${url}"`)).toBe(url);
    expect(webAddress(`"C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe" ${url}`)).toBe(
      url,
    );
    expect(webAddress(url)).toBe(url);
    expect(webAddress('START HTTP://EXAMPLE.COM/X')).toBe('http://example.com/X');
  });

  it("undoes cmd's caret escapes and drops trailing punctuation", () => {
    expect(webAddress('start https://example.com/?a=1^&b=2')).toBe('https://example.com/?a=1&b=2');
    expect(webAddress('(start https://example.com/x).')).toBe('https://example.com/x');
  });

  it('opens nothing that is not an http or https page', () => {
    expect(webAddress('notepad C:\\placeholder\\notes.txt')).toBeUndefined();
    expect(webAddress('start file:///C:/placeholder.txt')).toBeUndefined();
    expect(webAddress('start \\\\server\\share\\doc.pdf')).toBeUndefined();
    expect(webAddress('start javascript:alert(1)')).toBeUndefined();
    expect(webAddress('')).toBeUndefined();
  });
});

describe('a PC command that runs a web browser', () => {
  const url = 'https://example.com/page';

  it('names a browser, or hands the address to the default one', () => {
    for (const command of [
      `start chrome.exe "${url}"`,
      `"C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe" ${url}`,
      `msedge ${url}`,
      `microsoft-edge:${url}`,
      `"C:\\Program Files\\Internet Explorer\\iexplore.exe" ${url}`,
      `firefox.exe -new-tab ${url}`,
      `opera ${url}`,
      `start ${url}`,
      `cmd /c start "" "${url}"`,
      `explorer "${url}"`,
      `rundll32 url.dll,FileProtocolHandler ${url}`,
      url,
    ])
      expect(runsBrowser(command), command).toBe(true);
  });

  it('is not some other program, even with an address in it', () => {
    for (const command of [
      'notepad C:\\placeholder\\notes.txt',
      `excel.exe "${url}"`,
      `C:\\Tools\\chromecast-helper.exe ${url}`,
      `C:\\placeholder\\viewer.exe ${url}`,
    ])
      expect(runsBrowser(command), command).toBe(false);
  });
});
