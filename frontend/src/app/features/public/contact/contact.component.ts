import { Component } from '@angular/core';
import { RouterLink } from '@angular/router';

/** Contact page (ADR-036: compact header + cards; same data as before). */
@Component({
  selector: 'shk-contact',
  imports: [RouterLink],
  templateUrl: './contact.component.html',
  styleUrl: './contact.component.css',
})
export class ContactComponent {}
