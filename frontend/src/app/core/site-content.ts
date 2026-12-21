// The page text is plain: paragraphs, "## " headings and "- " bullets. It is turned into blocks that the template
// renders as text, so no page can inject markup into the site.
export type Block =
  | { kind: 'heading'; text: string }
  | { kind: 'paragraph'; text: string }
  | { kind: 'list'; items: string[] };

export function parseBlocks(text: string): Block[] {
  const blocks: Block[] = [];
  let paragraph: string[] = [];
  let list: string[] | null = null;

  const flushParagraph = (): void => {
    if (paragraph.length) blocks.push({ kind: 'paragraph', text: paragraph.join(' ') });
    paragraph = [];
  };
  const flushList = (): void => {
    if (list?.length) blocks.push({ kind: 'list', items: list });
    list = null;
  };

  for (const raw of text.split(/\r?\n/)) {
    const line = raw.trim();
    if (!line) {
      flushParagraph();
      flushList();
    } else if (line.startsWith('## ')) {
      flushParagraph();
      flushList();
      blocks.push({ kind: 'heading', text: line.slice(3).trim() });
    } else if (line.startsWith('- ')) {
      flushParagraph();
      (list ??= []).push(line.slice(2).trim());
    } else {
      flushList();
      paragraph.push(line);
    }
  }
  flushParagraph();
  flushList();
  return blocks;
}

// A page laid out as cards: the text before the first heading is the introduction, and each heading starts a section.
// A heading such as "1. Create an account" is a numbered step: the number is taken off the title and kept as `step`.
export interface Section {
  title: string;
  step: number | null;
  blocks: Exclude<Block, { kind: 'heading' }>[];
}

export function groupSections(blocks: Block[]): { intro: Exclude<Block, { kind: 'heading' }>[]; sections: Section[] } {
  const intro: Exclude<Block, { kind: 'heading' }>[] = [];
  const sections: Section[] = [];
  for (const b of blocks) {
    if (b.kind === 'heading') {
      const m = /^(\d{1,2})\.\s+(.*)$/.exec(b.text);
      sections.push({ title: m ? m[2] : b.text, step: m ? Number(m[1]) : null, blocks: [] });
    } else if (sections.length) {
      sections[sections.length - 1].blocks.push(b);
    } else {
      intro.push(b);
    }
  }
  return { intro, sections };
}

// Picks a picture for a section from its title. Nothing here changes what the page says.
export function iconFor(title: string): string {
  const t = title.toLowerCase();
  if (/afford|before you apply|check|safe|protect|never ask/.test(t)) return 'shield';
  if (/cost|fee|price|pay|borrow/.test(t)) return 'coins';
  if (/choice|change my mind|early/.test(t)) return 'choices';
  if (/who we are|about/.test(t)) return 'building';
  if (/reach|contact/.test(t)) return 'chat';
  if (/not happy|complain/.test(t)) return 'scale';
  if (/account|sign|register/.test(t)) return 'user';
  if (/when|date|time|instal/.test(t)) return 'calendar';
  return 'document';
}
