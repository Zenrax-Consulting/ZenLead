import { TestBed } from '@angular/core/testing';
import { MatDialogRef } from '@angular/material/dialog';
import { CampaignsModule } from '../campaigns-module';
import { NewCampaignDialog } from './dialogs';

describe('NewCampaignDialog', () => {
  const setup = async () => {
    const close = vi.fn();
    await TestBed.configureTestingModule({
      imports: [CampaignsModule],
      providers: [{ provide: MatDialogRef, useValue: { close } }]
    }).compileComponents();
    const fixture = TestBed.createComponent(NewCampaignDialog);
    fixture.detectChanges();
    return { fixture, close };
  };

  // Regression: the <form> had no [formGroup] and no FormsModule, so (ngSubmit) never fired and the browser did a native submit.
  it('closes with the trimmed name when the form is submitted', async () => {
    const { fixture, close } = await setup();
    const el = fixture.nativeElement as HTMLElement;
    const input = el.querySelector('input')!;
    input.value = '  Spring outreach  ';
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();

    const submit = new Event('submit', { cancelable: true });
    el.querySelector('form')!.dispatchEvent(submit);

    expect(close).toHaveBeenCalledWith('Spring outreach');
    expect(submit.defaultPrevented).toBe(true);
  });

  it('does not close on submit when the name is blank', async () => {
    const { fixture, close } = await setup();
    const input = (fixture.nativeElement as HTMLElement).querySelector('input')!;
    input.value = '   ';
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();

    (fixture.nativeElement as HTMLElement).querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }));

    expect(close).not.toHaveBeenCalled();
  });
});
