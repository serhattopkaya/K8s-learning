import { Component, OnInit } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ItemsService, Item } from './services/items';

@Component({
  selector: 'app-root',
  imports: [CommonModule, FormsModule],
  templateUrl: './app.html',
  styleUrl: './app.css',
})
export class App implements OnInit {
  items: Item[] = [];
  loading = false;
  error: string | null = null;

  newItem = {
    name: '',
    description: '',
  };

  constructor(private itemsService: ItemsService) {}

  ngOnInit(): void {
    this.loadItems();
  }

  loadItems(): void {
    this.loading = true;
    this.error = null;
    this.itemsService.getItems().subscribe({
      next: (items) => {
        this.items = items;
        this.loading = false;
      },
      error: (err) => {
        this.error = 'Failed to load items. Is the API running?';
        this.loading = false;
        console.error('Error loading items:', err);
      },
    });
  }

  addItem(): void {
    if (!this.newItem.name) return;

    this.itemsService
      .createItem({
        name: this.newItem.name,
        description: this.newItem.description || null,
      })
      .subscribe({
        next: () => {
          this.newItem = { name: '', description: '' };
          this.loadItems();
        },
        error: (err) => {
          this.error = 'Failed to add item.';
          console.error('Error adding item:', err);
        },
      });
  }
}
