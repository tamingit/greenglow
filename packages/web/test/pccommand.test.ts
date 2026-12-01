import { describe, expect, it } from 'vitest';
import { webAddress } from '../src/pccommand.ts';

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
