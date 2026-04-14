import { Injectable } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';

export interface Item {
  id: number;
  name: string;
  description: string | null;
  createdAt: string;
}

export interface CreateItemRequest {
  name: string;
  description: string | null;
}

@Injectable({
  providedIn: 'root',
})
export class ItemsService {
  private apiUrl = '/api/items';

  constructor(private http: HttpClient) {}

  getItems(): Observable<Item[]> {
    return this.http.get<Item[]>(this.apiUrl);
  }

  createItem(item: CreateItemRequest): Observable<Item> {
    return this.http.post<Item>(this.apiUrl, item);
  }
}
