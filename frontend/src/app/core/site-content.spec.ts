import { parseBlocks } from './site-content';

describe('parseBlocks', () => {
  it('splits headings, paragraphs and bullet lists', () => {
    const blocks = parseBlocks('Intro line one.\nline two.\n\n## Costs\n- Interest\n- Fee\n\nClosing.');

    expect(blocks).toEqual([
      { kind: 'paragraph', text: 'Intro line one. line two.' },
      { kind: 'heading', text: 'Costs' },
      { kind: 'list', items: ['Interest', 'Fee'] },
      { kind: 'paragraph', text: 'Closing.' },
    ]);
  });

  it('keeps markup as plain text', () => {
    const [block] = parseBlocks('<script>alert(1)</script>');

    expect(block).toEqual({ kind: 'paragraph', text: '<script>alert(1)</script>' });
  });

  it('returns nothing for empty text', () => {
    expect(parseBlocks('  \n ')).toEqual([]);
  });
});
