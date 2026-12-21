import { routes } from './app.routes';

describe('public website routes', () => {
  const site = routes.find((r) => r.path === 'site');

  it('gives the front page (/site) the home slug, since its URL has no :slug', () => {
    const front = site?.children?.find((r) => r.path === '' && r.pathMatch === 'full');

    expect(front).toBeDefined();
    expect(front?.data?.['slug']).toBe('home');
  });

  it('keeps the other site pages on the :slug route', () => {
    expect(site?.children?.some((r) => r.path === ':slug')).toBe(true);
  });
});
