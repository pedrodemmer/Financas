import { Pipe, PipeTransform } from '@angular/core';
import { Marked } from 'marked';

const markdown = new Marked({
  breaks: true,
  renderer: {
    html: () => '',
    image: () => '',
    link({ tokens }) {
      return this.parser.parseInline(tokens);
    },
  },
});

@Pipe({ name: 'chieMarkdown' })
export class ChieMarkdown implements PipeTransform {
  transform(texto: string): string {
    return markdown.parse(texto, { async: false });
  }
}
