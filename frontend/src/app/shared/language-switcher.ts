import { Component, inject } from '@angular/core';
import { I18n, LANGUAGES, TranslatePipe } from '../core/i18n';

// Visible on every public page, the sign-in page and the signed-in shell. A signed-in consumer's choice is saved to the account.
@Component({
  selector: 'app-language-switcher',
  imports: [TranslatePipe],
  styles: `
    :host { display: inline-flex; align-items: center; gap: .4rem; }
    label { font-size: .9rem; }
    select { font: inherit; min-height: 44px; padding: .35rem .5rem; border: 1px solid #5b6472; border-radius: 6px; background: #fff; color: #1d2733; width: auto; }
    .sr-only { position: absolute; width: 1px; height: 1px; overflow: hidden; clip: rect(0 0 0 0); white-space: nowrap; }
  `,
  template: `
    <label [attr.for]="id">{{ 'lang.label' | t }}</label>
    <select [id]="id" [value]="i18n.lang()" (change)="choose($event)">
      @for (l of languages; track l.code) {
        <option [value]="l.code" [selected]="l.code === i18n.lang()" [attr.lang]="l.code">{{ l.name }}</option>
      }
    </select>
    <span class="sr-only" role="status" aria-live="polite">{{ i18n.saved() }}</span>
  `,
})
export class LanguageSwitcher {
  protected readonly i18n = inject(I18n);
  protected readonly languages = LANGUAGES;
  protected readonly id = `lang-${Math.random().toString(36).slice(2, 8)}`;

  protected choose(event: Event): void {
    void this.i18n.use((event.target as HTMLSelectElement).value);
  }
}
