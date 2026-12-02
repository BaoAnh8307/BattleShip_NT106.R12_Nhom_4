"""BattleShip IPv4 LAN discovery. Credentials and game traffic stay on TCP."""
from contextlib import contextmanager
from ipaddress import IPv4Address
import logging
import re
import socket
from threading import Event, Thread
from uuid import uuid4

PORT = 5001
QUERY = re.compile(rb"BATTLESHIP_DISCOVER/1 ([0-9a-f]{32})")


@contextmanager
def advertise(address):
    host, tcp_port = address
    stop = Event()
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as listener, socket.socket(
        socket.AF_INET, socket.SOCK_DGRAM
    ) as sender:
        try:
            listener.bind(("", PORT))
            listener.settimeout(0.25)
            sender.bind((host, 0))
        except OSError as exc:
            logging.warning("UDP discovery unavailable on port %d: %s", PORT, exc)
            yield
            return

        instance = uuid4().hex.encode("ascii")
        name = socket.gethostname().encode("utf-8")[:128]

        def serve():
            while not stop.is_set():
                try:
                    packet, peer = listener.recvfrom(512)
                    query = QUERY.fullmatch(packet)
                    if query and (not IPv4Address(host).is_loopback or IPv4Address(peer[0]).is_loopback):
                        response = b" ".join((b"BATTLESHIP_SERVER/1", query[1], str(tcp_port).encode(), instance, name))
                        sender.sendto(response, peer)
                except socket.timeout:
                    continue
                except OSError as exc:
                    logging.debug("UDP discovery: %s", exc)

        thread = Thread(target=serve, name="lan-discovery", daemon=True)
        thread.start()
        logging.info("BattleShip LAN discovery listening on UDP %d", PORT)
        try:
            yield
        finally:
            stop.set()
            thread.join()
