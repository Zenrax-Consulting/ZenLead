import { expect, type Locator, type Page } from '@playwright/test';

/** Shared helpers for Angular Material controls. Selectors are by role and label first. */
export abstract class BasePage {
  constructor(readonly page: Page) {}

  /** Picks an option in a mat-select found by its label. */
  async selectOption(label: string | RegExp, option: string | RegExp, scope: Page | Locator = this.page): Promise<void> {
    await scope.getByRole('combobox', { name: label }).click();
    await this.page.getByRole('option', { name: option, exact: typeof option === 'string' }).click();
    await expect(this.page.getByRole('listbox')).toHaveCount(0);
  }

  /** Types into a mat-autocomplete input and picks the matching option. */
  async autocomplete(input: Locator, text: string, option: string | RegExp = text): Promise<void> {
    await input.fill(text);
    await this.page.getByRole('option', { name: option }).first().click();
  }

  snackBar(): Locator { return this.page.locator('.mat-mdc-snack-bar-container'); }

  dialog(): Locator { return this.page.getByRole('dialog'); }

  /** Data rows of Material tables in `scope` (header rows excluded). */
  tableRows(scope: Page | Locator = this.page): Locator {
    return scope.locator('tr.mat-mdc-row');
  }

  rowFor(text: string | RegExp, scope: Page | Locator = this.page): Locator {
    return this.tableRows(scope).filter({ hasText: text });
  }
}
