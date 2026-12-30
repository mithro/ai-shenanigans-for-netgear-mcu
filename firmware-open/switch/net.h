#ifndef NET_H
#define NET_H

#include <stdint.h>

extern __xdata uint8_t mac_address[6];
extern __xdata uint8_t ip_address[4];
extern __xdata uint16_t frames_received, frames_sent;

// Lets the ports and the 8051 exchange frames, and starts the packet DMA
void net_init(void);

// Handles one received frame, if there is one.  Answers ARP and ping.
void net_poll(void);

#endif
