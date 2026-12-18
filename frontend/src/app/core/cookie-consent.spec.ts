import { CookieConsent } from './cookie-consent';

describe('CookieConsent', () => {
  beforeEach(() => localStorage.removeItem('lms.cookie-consent'));

  it('allows no analytics until the visitor accepts', () => {
    const consent = new CookieConsent();

    expect(consent.choice()).toBeNull();
    expect(consent.analyticsAllowed).toBe(false);
    consent.decline();
    expect(consent.analyticsAllowed).toBe(false);
    consent.accept();
    expect(consent.analyticsAllowed).toBe(true);
  });

  it('remembers the choice and can be reset', () => {
    new CookieConsent().accept();

    const next = new CookieConsent();
    expect(next.choice()).toBe('accepted');
    next.reset();
    expect(next.choice()).toBeNull();
  });
});
