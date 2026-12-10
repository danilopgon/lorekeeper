import AxeBuilder from '@axe-core/playwright';
import { expect, type Page, type TestInfo } from '@playwright/test';

const wcagTags = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'];

/**
 * Fails the test when axe finds WCAG 2.2 AA violations on the current page,
 * and attaches a full-page screenshot of the checked state to the report.
 */
export async function expectAccessibleState(page: Page, testInfo: TestInfo, state: string) {
  await testInfo.attach(state, {
    body: await page.screenshot({ fullPage: true }),
    contentType: 'image/png',
  });
  const results = await new AxeBuilder({ page }).withTags(wcagTags).analyze();
  const violations = results.violations.map(({ id, impact, nodes }) => ({
    id,
    impact,
    targets: nodes.map((node) => node.target.join(' ')),
  }));
  expect(violations, `accessibility violations in "${state}"`).toEqual([]);
}
