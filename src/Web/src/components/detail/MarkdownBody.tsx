import type { ReactNode } from 'react';

function renderInline(text: string): ReactNode[] {
  const nodes: ReactNode[] = [];
  let i = 0;
  let key = 0;

  while (i < text.length) {
    if (text[i] === '`') {
      const end = text.indexOf('`', i + 1);
      if (end > i + 1) {
        nodes.push(<code className="md-inline-code" key={key++}>{text.slice(i + 1, end)}</code>);
        i = end + 1;
        continue;
      }
    }
    if (text.startsWith('**', i)) {
      const end = text.indexOf('**', i + 2);
      if (end > i + 2) {
        nodes.push(<strong key={key++}>{text.slice(i + 2, end)}</strong>);
        i = end + 2;
        continue;
      }
    }
    if (text[i] === '[') {
      const closeBracket = text.indexOf(']', i + 1);
      if (closeBracket > i + 1 && text[closeBracket + 1] === '(') {
        const closeParen = text.indexOf(')', closeBracket + 2);
        if (closeParen > closeBracket + 2) {
          const label = text.slice(i + 1, closeBracket);
          const href = text.slice(closeBracket + 2, closeParen);
          if (href.startsWith('http://') || href.startsWith('https://')) {
            nodes.push(
              <a className="md-link" key={key++} href={href} target="_blank" rel="noreferrer">
                {label}
              </a>
            );
            i = closeParen + 1;
            continue;
          }
        }
      }
    }
    const nextSpecial = [
      text.indexOf('`', i + 1),
      text.indexOf('**', i + 1),
      text.indexOf('[', i + 1)
    ].filter((pos) => pos > i);
    const next = nextSpecial.length > 0 ? Math.min(...nextSpecial) : text.length;
    if (next > i) nodes.push(text.slice(i, next));
    i = next;
  }

  return nodes;
}

export function MarkdownBody({ text }: { text: string }) {
  const lines = text.replaceAll('\r\n', '\n').split('\n');
  const blocks: ReactNode[] = [];
  let i = 0;
  let key = 0;

  while (i < lines.length) {
    const line = lines[i];
    const trimmed = line.trimStart();

    if (trimmed.startsWith('```')) {
      const lang = trimmed.slice(3).trim();
      const codeLines: string[] = [];
      i++;
      while (i < lines.length && !lines[i].trimStart().startsWith('```')) {
        codeLines.push(lines[i]);
        i++;
      }
      if (i < lines.length) i++;
      blocks.push(
        <pre className="md-code" key={key++} data-lang={lang || undefined}>
          <code>{codeLines.join('\n')}</code>
        </pre>
      );
      continue;
    }

    if (!line.trim()) {
      i++;
      continue;
    }

    if (line.startsWith('#')) {
      let level = 0;
      while (level < 4 && level < line.length && line[level] === '#') level++;
      if (level > 0 && line[level] === ' ') {
        blocks.push(
          <div className={`md-heading md-h${level}`} key={key++}>
            {renderInline(line.slice(level + 1))}
          </div>
        );
        i++;
        continue;
      }
    }

    if (line.trimStart().startsWith('> ')) {
      const quoteLines: string[] = [];
      while (i < lines.length && lines[i].trimStart().startsWith('> ')) {
        quoteLines.push(lines[i].trimStart().slice(2));
        i++;
      }
      blocks.push(
        <blockquote className="md-quote" key={key++}>
          {renderInline(quoteLines.join('\n'))}
        </blockquote>
      );
      continue;
    }

    if (/^[-*]\s+/.test(line.trimStart())) {
      const items: string[] = [];
      while (i < lines.length && /^[-*]\s+/.test(lines[i].trimStart())) {
        items.push(lines[i].trimStart().replace(/^[-*]\s+/, ''));
        i++;
      }
      blocks.push(
        <ul className="md-list" key={key++}>
          {items.map((item, idx) => (
            <li key={idx}>{renderInline(item)}</li>
          ))}
        </ul>
      );
      continue;
    }

    if (/^\d+\.\s+/.test(line.trimStart())) {
      const items: string[] = [];
      while (i < lines.length && /^\d+\.\s+/.test(lines[i].trimStart())) {
        items.push(lines[i].trimStart().replace(/^\d+\.\s+/, ''));
        i++;
      }
      blocks.push(
        <ol className="md-list" key={key++}>
          {items.map((item, idx) => (
            <li key={idx}>{renderInline(item)}</li>
          ))}
        </ol>
      );
      continue;
    }

    const paraLines: string[] = [];
    while (
      i < lines.length &&
      lines[i].trim() &&
      !lines[i].trimStart().startsWith('```') &&
      !lines[i].trimStart().startsWith('> ') &&
      !lines[i].startsWith('#') &&
      !/^([-*]|\d+\.)\s+/.test(lines[i].trimStart())
    ) {
      paraLines.push(lines[i]);
      i++;
    }
    blocks.push(
      <p className="md-para" key={key++}>
        {renderInline(paraLines.join('\n'))}
      </p>
    );
  }

  return <div className="md-body">{blocks}</div>;
}
