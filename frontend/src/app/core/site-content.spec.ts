import { groupSections, iconFor, parseBlocks } from './site-content';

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

describe('groupSections', () => {
  it('puts the text before the first heading in the introduction and starts a section at each heading', () => {
    const { intro, sections } = groupSections(parseBlocks('Hello.\n\n## Costs\n- A\n- B\n\nNote.\n\n## 2. Next step\nText.'));

    expect(intro).toEqual([{ kind: 'paragraph', text: 'Hello.' }]);
    expect(sections.map((s) => [s.title, s.step, s.blocks.length])).toEqual([
      ['Costs', null, 2],
      ['Next step', 2, 1],
    ]);
  });

  it('copes with a page that has no headings', () => {
    expect(groupSections(parseBlocks('Just text.'))).toEqual({ intro: [{ kind: 'paragraph', text: 'Just text.' }], sections: [] });
  });
});

describe('iconFor', () => {
  it('chooses a picture from the section title and falls back to a document', () => {
    expect(iconFor('What it costs')).toBe('coins');
    expect(iconFor('Before you apply')).toBe('shield');
    expect(iconFor('Something else')).toBe('document');
  });
});
