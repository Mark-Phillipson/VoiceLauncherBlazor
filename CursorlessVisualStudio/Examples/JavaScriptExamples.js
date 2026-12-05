// JavaScript examples for exercising Cursorless scopes in Visual Studio.
// Move the caret into each construct and try element, funk, arg, map, list,
// key, value, string, comment, interior and delimiter selections.

const serviceUrl = "https://example.test/api/items";
const message = 'A quoted string with a property-like value: "not syntax"';

/* Multiline comment:
   braces { }, brackets [ ], and parentheses ( ) inside comments are ignored.
*/

const settings = {
    name: "Cursorless demo",
    enabled: true,
    retry: {
        count: 3,
        delays: [100, 250, 500],
    },
    labels: ["alpha", "beta", "gamma"],
    callback: (item) => item.name.toUpperCase(),
};

const numbers = [1, 2, 3, 4];
const nestedArrays = [
    ["north", "south"],
    ["east", "west"],
];

function calculateTotal(items, taxRate = 0.2) {
    const subtotal = items.reduce((total, item) => {
        return total + item.price * item.quantity;
    }, 0);

    return subtotal + subtotal * taxRate;
}

const formatItem = function (item) {
    return `${item.name}: £${item.price.toFixed(2)}`;
};

const findItem = (items, id) => {
    return items.find((item) => item.id === id);
};

const getDisplayName = item => item?.profile?.displayName ?? "Unknown";

class ShoppingCart {
    constructor(currency = "GBP") {
        this.currency = currency;
        this.items = [];
    }

    add(item) {
        this.items.push({
            ...item,
            quantity: item.quantity ?? 1,
        });
    }

    get total() {
        return calculateTotal(this.items);
    }

    static from(items) {
        const cart = new ShoppingCart();
        items.forEach(item => cart.add(item));
        return cart;
    }
}

async function loadItems(url = serviceUrl) {
    try {
        const response = await fetch(url, {
            method: "GET",
            headers: {
                Accept: "application/json",
                "X-Demo-Client": "Cursorless",
            },
        });

        if (!response.ok) {
            throw new Error(`Request failed: ${response.status}`);
        }

        return await response.json();
    } catch (error) {
        console.error("Unable to load items", error);
        throw error;
    }
}

export {
    calculateTotal,
    findItem,
    formatItem,
    getDisplayName,
    loadItems,
    settings,
    ShoppingCart,
};

// Delimiter stress cases: nested calls, object literals, arrays, and templates.
const stress = buildResult(
    { outer: { inner: [1, 2, { value: "deep" }] } },
    (value) => transform(value, { mode: "safe" }),
);
