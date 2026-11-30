import { TestBed } from '@angular/core/testing';
import { MatDialogRef } from '@angular/material/dialog';
import { of } from 'rxjs';
import { CampaignsSharedModule } from '../campaigns-shared-module';
import { CampaignsService } from '../campaigns.service';
import { CampaignPickerDialog } from './campaign-picker-dialog';

describe('CampaignPickerDialog', () => {
  // Regression: the "New campaign" <form> had no [formGroup] and no FormsModule, so (ngSubmit) never fired.
  it('creates a campaign from the new-name form and closes with it', async () => {
    const create = vi.fn(() => of({ id: 'c9', name: 'Autumn' }));
    const close = vi.fn();
    await TestBed.configureTestingModule({
      imports: [CampaignsSharedModule],
      providers: [
        { provide: CampaignsService, useValue: { list: vi.fn(() => of([])), create } },
        { provide: MatDialogRef, useValue: { close } }
      ]
    }).compileComponents();
    const fixture = TestBed.createComponent(CampaignPickerDialog);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;

    const input = el.querySelector('form.new input') as HTMLInputElement;
    input.value = ' Autumn ';
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    const submit = new Event('submit', { cancelable: true });
    el.querySelector('form.new')!.dispatchEvent(submit);

    expect(create).toHaveBeenCalledTimes(1);
    expect((create.mock.calls[0] as unknown[])[0]).toMatchObject({ name: 'Autumn' });
    expect(close).toHaveBeenCalledWith({ id: 'c9', name: 'Autumn' });
    expect(submit.defaultPrevented).toBe(true);
  });
});
