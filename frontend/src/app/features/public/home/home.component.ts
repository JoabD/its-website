import { Component } from '@angular/core';
import { RouterLink } from '@angular/router';

interface Modality {
  readonly icon: string;
  readonly title: string;
  readonly text: string;
}

/**
 * Home page (ADR-036). Same copy and real photos as the original Blade home, laid out with the
 * public design system: a full-width banner (/img/hero-shekinah.webp, logo and headline baked
 * in, so the h1 is visually hidden) over a navy band with the CTAs, stats and modalities, value cards, "Conócenos" card (mission merged in),
 * "Ofrecemos" + "Dirigido a", a photo mosaic (horizontal scroll-snap row on phones — native swipe,
 * so the old carousel and its Ionic gesture directive are no longer needed) and a final CTA.
 * Section ids (#conocenos, #ofrecemos, #dirigido-a, #galeria) are kept for the footer links.
 * Fully static, so it is still prerendered.
 */
@Component({
  selector: 'shk-home',
  imports: [RouterLink],
  templateUrl: './home.component.html',
  styleUrl: './home.component.css',
})
export class HomeComponent {
  protected readonly modalities: readonly Modality[] = [
    { icon: 'bi-building', title: 'Presencial', text: 'Clases en las sedes regionales del instituto.' },
    { icon: 'bi-laptop', title: 'En línea', text: 'Estudia desde donde estés, a tu ritmo.' },
    { icon: 'bi-mortarboard', title: 'Diplomado', text: 'Veinte semanas de especialización ministerial.' },
  ];

  protected readonly galleryImages: readonly string[] = [
    '/img/instituto-5.jpg',
    '/img/instituto-6.jpg',
    '/img/instituto-3.jpg',
    '/img/instituto-4.jpg',
    '/img/instituto-7.jpg',
    '/img/instituto-8.jpg',
  ];
}
