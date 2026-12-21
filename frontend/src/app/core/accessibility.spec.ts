import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { Type } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import axe from 'axe-core';
import { Login } from '../pages/login/login';
import { ConsumerRecover } from '../pages/consumer/recover';
import { ConsumerRegister } from '../pages/consumer/register';
import { SiteLayout } from '../pages/site/site-layout';

// Requirement 10.12: an automated accessibility check on the key consumer screens (WCAG 2.1 A and AA rules).
// jsdom has no layout or rendering, so the rules that need a real browser are switched off here:
//  - color-contrast needs real painted colours (check contrast in a browser or with a design tool).
//  - region, landmark-one-main and page-has-heading-one look at the whole page, not the component under test.
// A manual audit with a screen reader and a real browser is still needed once a year.
const OPTIONS: axe.RunOptions = {
  runOnly: { type: 'tag', values: ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'best-practice'] },
  rules: {
    'color-contrast': { enabled: false },
    region: { enabled: false },
    'landmark-one-main': { enabled: false },
    'page-has-heading-one': { enabled: false },
    'scrollable-region-focusable': { enabled: false },
  },
};

async function violationsIn(component: Type<unknown>): Promise<string[]> {
  TestBed.configureTestingModule({ providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
  const fixture = TestBed.createComponent(component);
  fixture.detectChanges();
  await fixture.whenStable();
  fixture.detectChanges();

  document.body.appendChild(fixture.nativeElement);
  try {
    const results = await axe.run(fixture.nativeElement as HTMLElement, OPTIONS);
    return results.violations.map((v) => `${v.id}: ${v.help} (${v.nodes.map((n) => n.target.join(' ')).join('; ')})`);
  } finally {
    fixture.nativeElement.remove();
  }
}

describe('accessibility (axe, WCAG 2.1 A and AA)', () => {
  it('actually finds problems in a bad page, so a pass above means something', async () => {
    const bad = document.createElement('div');
    bad.innerHTML = '<img src="logo.png"><input type="text"><button></button>';
    document.body.appendChild(bad);
    try {
      const results = await axe.run(bad, OPTIONS);
      const ids = results.violations.map((v) => v.id);

      expect(ids).toEqual(expect.arrayContaining(['image-alt', 'label', 'button-name']));
    } finally {
      bad.remove();
    }
  });

  const screens: [string, Type<unknown>][] = [
    ['sign in', Login],
    ['create an account', ConsumerRegister],
    ['reset password', ConsumerRecover],
    ['public site layout', SiteLayout],
  ];

  for (const [name, component] of screens) {
    it(`${name} has no violations`, async () => {
      expect(await violationsIn(component)).toEqual([]);
    });
  }
});
